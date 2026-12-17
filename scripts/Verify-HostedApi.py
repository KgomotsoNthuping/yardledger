"""Run only against a disposable synthetic demonstration workspace."""
import argparse
import datetime as dt
import json
import http.client
import os
from pathlib import Path
import re
import ssl
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

HEADER = b'transactionId,postedDate,amountCents,reference\n'
MAX_RESPONSE = 8 * 1024 * 1024


class Failure(Exception):
    pass


def require(condition, label):
    if not condition:
        raise Failure(label)


def validate_url(value, allow_loopback):
    parsed = urllib.parse.urlsplit(value)
    require(not (parsed.username or parsed.password or parsed.query or parsed.fragment)
            and parsed.path in ('', '/') and parsed.hostname, 'Use a bare API origin.')
    require(parsed.scheme == 'https' or (allow_loopback and parsed.scheme == 'http'
            and parsed.hostname == '127.0.0.1'), 'HTTPS is required outside explicit local CI.')
    return value.rstrip('/')


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class Api:
    def __init__(self, origin, token):
        self.origin = origin
        self.token = token
        self.opener = urllib.request.build_opener(NoRedirect(),
            urllib.request.HTTPSHandler(context=ssl.create_default_context()))

    def request(self, label, path, expected=(200,), *, body=None, content_type=None,
                private=True, method=None):
        require(path.startswith('/') and not path.startswith('//'), 'Invalid probe path.')
        headers = {'Accept': '*/*'}
        if private:
            headers['Authorization'] = 'Bearer ' + self.token
        if content_type:
            headers['Content-Type'] = content_type
        request = urllib.request.Request(self.origin + path, data=body, headers=headers,
                                         method=method)
        try:
            response = self.opener.open(request, timeout=30)
        except urllib.error.HTTPError as error:
            response = error
        except (OSError, urllib.error.URLError) as error:
            raise Failure(label + ': connection or TLS verification failed.') from error
        with response:
            status = response.code
            require(status in expected, f'{label}: unexpected HTTP {status}.')
            data = response.read(MAX_RESPONSE + 1)
            require(len(data) <= MAX_RESPONSE, label + ': response exceeded probe bound.')
            require(self.token.encode() not in data, label + ': authentication token echoed.')
            if private and status < 300:
                require('no-store' in response.headers.get('Cache-Control', '').lower(),
                        label + ': private response is cacheable.')
            return status, response.headers, data

    def json(self, label, path, *, value=None, expected=(200,), private=True):
        payload = None if value is None else json.dumps(value).encode()
        _, headers, body = self.request(label, path, expected, body=payload,
            content_type='application/json' if payload is not None else None, private=private)
        require(headers.get_content_type() == 'application/json', label + ': unexpected media type.')
        return json.loads(body)

    def upload(self, label, account, csv, expected=(200,)):
        boundary = 'yardledger-' + uuid.uuid4().hex
        body = (f'--{boundary}\r\nContent-Disposition: form-data; name="file"; '
                'filename="synthetic.csv"\r\nContent-Type: text/csv\r\n\r\n').encode()
        body += csv + f'\r\n--{boundary}--\r\n'.encode()
        status, headers, data = self.request(label, f'/api/v1/bank-accounts/{account}/imports',
            expected, body=body, content_type=f'multipart/form-data; boundary={boundary}')
        if status == 200:
            require(headers.get_content_type() == 'application/json', label + ': unexpected media type.')
            return json.loads(data)
        return status


def sized_csv(size, transaction):
    line = f'{transaction},2026-07-03,100,'.encode() + ('界' * 200).encode()
    padding = size - len(HEADER) - 800 * (len(line) + 1)
    require(0 <= padding <= 800 * 56, 'Invalid boundary fixture.')
    rows = []
    for _ in range(800):
        spaces = min(56, padding)
        rows.append(line + b' ' * spaces + b'\n')
        padding -= spaces
    result = HEADER + b''.join(rows)
    require(len(result) == size, 'Incorrect boundary fixture length.')
    return result


def public_checks(api):
    for name in ('live', 'ready'):
        _, _, data = api.request('Health ' + name, '/health/' + name, private=False)
        require(data == b'Healthy', 'Health ' + name + ': unhealthy.')
    status = api.json('API status', '/api/v1/status', private=False)
    require(status == {'service': 'YardLedger', 'apiVersion': 'v1'}, 'Wrong API identity.')
    contract = api.json('OpenAPI', '/openapi/v1.json', private=False)
    for path in ('/api/v1/tenants/{tenantId}/statements/pdf', '/api/v1/bank-accounts/{accountId}/imports'):
        require(path in contract['paths'], 'Required OpenAPI route missing.')
    _, headers, data = api.request('Scalar', '/scalar/v1', private=False)
    require(headers.get_content_type() == 'text/html' and b'scalar' in data.lower(), 'Scalar page missing.')
    _, headers, _ = api.request('Anonymous private route', '/api/v1/properties', (401,), private=False)
    require(headers.get_content_type() == 'application/problem+json', 'Anonymous error contract changed.')
    print('PASS: liveness, migration-aware readiness, API identity, OpenAPI, Scalar and anonymous denial.')


def statement(api, tenant):
    return api.json('JSON statement', f'/api/v1/tenants/{tenant}/statements?from=2026-07-01&to=2026-07-31')


def tool_output(command, pdf):
    try:
        result = subprocess.run(command, input=pdf, stdout=subprocess.PIPE,
                                stderr=subprocess.DEVNULL, timeout=20, check=True)
        return result.stdout.decode('utf-8')
    except (OSError, subprocess.SubprocessError, UnicodeError) as error:
        raise Failure('Independent PDF inspection failed; install Poppler.') from error


def verify_statement(api, tenant):
    data = statement(api, tenant)
    require(data['openingBalanceCents'] == 0 and data['closingBalanceCents'] == 225000,
            'Statement totals differ from synthetic expected amounts.')
    lines = data['lines']
    require(len(lines) == 3 and sum(line['debitCents'] - line['creditCents'] for line in lines) == 225000,
            'Statement movement reconciliation failed.')
    balance = api.json('Receivable balance', f'/api/v1/tenants/{tenant}/receivable-balance')
    require(balance['balanceCents'] == 225000, 'Persisted balance differs.')
    _, headers, pdf = api.request('PDF statement',
        f'/api/v1/tenants/{tenant}/statements/pdf?from=2026-07-01&to=2026-07-31')
    require(headers.get_content_type() == 'application/pdf' and pdf.startswith(b'%PDF-')
            and 'attachment' in headers.get('Content-Disposition', '').lower(), 'PDF download contract failed.')
    text = tool_output(['pdftotext', '-layout', '-', '-'], pdf)
    require(re.search(r'Opening balance\s+0\.00\b', text) and
            re.search(r'Closing balance\s+2250\.00\b', text), 'Downloaded PDF totals differ from JSON.')
    fonts = tool_output(['pdffonts', '-'], pdf).splitlines()[2:]
    require(len(fonts) >= 2 and all(len(line.split()) >= 7 and line.split()[-5] == 'yes' for line in fonts),
            'Published PDF does not embed both statement fonts.')
    print('PASS: persisted balance, JSON movements, downloaded PDF totals and embedded fonts.')


def create(api, route, value):
    result = api.json('Create synthetic fixture', '/api/v1/' + route, value=value, expected=(201,))
    return str(uuid.UUID(result['id']))


def seed(api):
    reference = 'HOST-' + uuid.uuid4().hex.upper()
    tenant = create(api, 'tenants', {'firstName': 'Synthetic', 'lastName': 'Host probe',
                                      'paymentReference': reference})
    api.json('Manual charge', '/api/v1/journals', expected=(201,), value={
        'tenantId': tenant, 'sourceId': str(uuid.uuid4()), 'postingDate': '2026-07-01',
        'lines': [{'account': 1100, 'debitCents': 250000, 'creditCents': 0},
                  {'account': 4000, 'debitCents': 0, 'creditCents': 250000}]})
    account = create(api, 'bank-accounts', {'label': 'Synthetic host verification'})
    first = f'HOST-A,2026-07-02,10000,{reference}\n'.encode()
    second = f'HOST-B,2026-07-03,15000,{reference}\n'.encode()
    require(api.upload('First import', account, HEADER + first) == {'posted': 1, 'replayed': 0, 'pending': 0},
            'First import did not post exactly once.')
    require(api.upload('Identical replay', account, HEADER + first) == {'posted': 0, 'replayed': 1, 'pending': 0},
            'Identical replay failed.')
    require(api.upload('Overlapping import', account, HEADER + first + second) ==
            {'posted': 1, 'replayed': 1, 'pending': 0}, 'Overlapping import failed.')
    require(api.upload('512 KiB CSV', account, sized_csv(524288, 'BOUNDARY-A')) ==
            {'posted': 0, 'replayed': 799, 'pending': 1}, 'Valid maximum-size file rejected.')
    api.upload('512 KiB plus one', account, sized_csv(524289, 'BOUNDARY-B'), (400,))
    api.upload('Over 1 MiB request', account, b'x' * 1048577, (400, 413))
    print('PASS: import, identical replay, overlap and hosted upload boundaries.')
    verify_statement(api, tenant)
    billing_tenant = create(api, 'tenants', {'firstName': 'Synthetic', 'lastName': 'Restart probe',
                                            'paymentReference': 'BILL-' + uuid.uuid4().hex.upper()})
    property_id = create(api, 'properties', {'name': 'Synthetic restart yard', 'address': 'Synthetic address'})
    unit = create(api, f'properties/{property_id}/units', {'number': 'Room 1'})
    # Use a completed South African month so the next startup must catch up just one rent.
    last = dt.datetime.now(dt.timezone(dt.timedelta(hours=2))).date().replace(day=1) - dt.timedelta(days=1)
    first_day = last.replace(day=1)
    lease = create(api, 'leases', {'unitId': unit, 'tenantId': billing_tenant,
        'startDate': first_day.isoformat(), 'endDate': last.isoformat(), 'monthlyRentCents': 123400,
        'depositCents': 0})
    return {'origin': api.origin, 'tenant': tenant, 'account': account, 'reference': reference,
            'billingTenant': billing_tenant, 'lease': lease, 'from': first_day.isoformat(), 'to': last.isoformat()}


def verify(api, state):
    require(state['origin'] == api.origin, 'State belongs to another API origin.')
    for field in ('tenant', 'account', 'billingTenant', 'lease'):
        uuid.UUID(state[field])
    require(re.fullmatch(r'HOST-[0-9A-F]{32}', state['reference']), 'Invalid fixture reference.')
    first_day, last_day = (dt.date.fromisoformat(state[key]) for key in ('from', 'to'))
    require(first_day.day == 1 and first_day <= last_day and first_day.month == last_day.month,
            'Invalid billing fixture dates.')
    first = f"HOST-A,2026-07-02,10000,{state['reference']}\n".encode()
    second = f"HOST-B,2026-07-03,15000,{state['reference']}\n".encode()
    require(api.upload('Post-restart overlap replay', state['account'], HEADER + first + second) ==
            {'posted': 0, 'replayed': 2, 'pending': 0}, 'Bank identity did not survive restart.')
    verify_statement(api, state['tenant'])
    deadline = time.monotonic() + 90
    while True:
        result = api.json('Restart billing', f"/api/v1/tenants/{state['billingTenant']}/statements"
                          f"?from={first_day.isoformat()}&to={last_day.isoformat()}")
        if result['lines']:
            require(result['openingBalanceCents'] == 0 and result['closingBalanceCents'] == 123400
                    and len(result['lines']) == 1 and result['lines'][0]['sourceType'] == 'rent'
                    and result['lines'][0]['debitCents'] == 123400, 'Restart billing posted an incorrect charge.')
            break
        require(time.monotonic() < deadline, 'Startup billing did not catch up within 90 seconds.')
        time.sleep(2)
    api.json('Persisted lease', '/api/v1/leases/' + state['lease'])
    print('PASS: restart persistence, replay and exactly one catch-up rent charge.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--url', required=True)
    parser.add_argument('--phase', choices=('seed', 'verify'), required=True)
    parser.add_argument('--state', type=Path, required=True)
    parser.add_argument('--allow-loopback-http', action='store_true')
    parser.add_argument('--synthetic-only', action='store_true', required=True,
                        help='Confirm use of a dedicated synthetic demo landlord, not a real tenant workspace.')
    args = parser.parse_args()
    try:
        origin = validate_url(args.url, args.allow_loopback_http)
        token = os.environ.get('YARDLEDGER_TOKEN', '')
        require(re.fullmatch(r'[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+', token),
                'Set YARDLEDGER_TOKEN privately to a valid demo token.')
        api = Api(origin, token)
        if args.phase == 'seed':
            require(not args.state.exists(), 'State already exists; verify it or choose a new synthetic workspace.')
            args.state.parent.mkdir(parents=True, exist_ok=True)
            public_checks(api)
            state = seed(api)
            with args.state.open('x', encoding='utf-8') as file:
                json.dump(state, file)
            print('Seed complete. Restart only the API service, then run the verify phase twice with a restart between runs.')
        else:
            state = json.loads(args.state.read_text(encoding='utf-8'))
            public_checks(api)
            verify(api, state)
        return 0
    except Failure as error:
        print('FAIL: ' + str(error), file=sys.stderr)
    except (OSError, ValueError, KeyError, TypeError, http.client.HTTPException):
        print('FAIL: malformed response, local state or probe environment.', file=sys.stderr)
    return 1


if __name__ == '__main__':
    sys.exit(main())
