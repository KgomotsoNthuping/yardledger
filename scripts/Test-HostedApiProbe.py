import csv
import importlib.util
import io
from pathlib import Path
import threading
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

spec = importlib.util.spec_from_file_location('probe', Path(__file__).with_name('Verify-HostedApi.py'))
probe = importlib.util.module_from_spec(spec)
spec.loader.exec_module(probe)


class ProbeTests(unittest.TestCase):
    def test_https_required_except_explicit_loopback(self):
        self.assertEqual(probe.validate_url('https://example.invalid/', False), 'https://example.invalid')
        self.assertEqual(probe.validate_url('http://127.0.0.1:5180', True), 'http://127.0.0.1:5180')
        for invalid in ('http://example.invalid', 'http://localhost:5180', 'https://user:pass@example.invalid',
                        'https://example.invalid/path', 'https://example.invalid/?query=1'):
            with self.subTest(invalid=invalid), self.assertRaises(probe.Failure):
                probe.validate_url(invalid, True)

    def test_exact_csv_boundaries_are_valid_and_equivalent(self):
        for size in (524288, 524289):
            with self.subTest(size=size):
                data = probe.sized_csv(size, 'BOUNDARY-A')
                self.assertEqual(len(data), size)
                rows = list(csv.reader(io.StringIO(data.decode())))
                self.assertEqual(rows[0], ['transactionId', 'postedDate', 'amountCents', 'reference'])
                self.assertEqual(len(rows), 801)
                self.assertTrue(all(row[:3] == ['BOUNDARY-A', '2026-07-03', '100']
                                    and row[3].strip() == '界' * 200 and len(row[3]) <= 256 for row in rows[1:]))

    def test_redirect_is_not_followed_and_private_response_requires_no_store(self):
        visited = []

        class Handler(BaseHTTPRequestHandler):
            def do_GET(self):
                visited.append((self.path, self.headers.get('Authorization')))
                if self.path == '/redirect':
                    self.send_response(302)
                    self.send_header('Location', '/destination')
                else:
                    self.send_response(200)
                    if self.path != '/cacheable':
                        self.send_header('Cache-Control', 'no-store')
                self.end_headers()
                self.wfile.write(b'abc.def.ghi' if self.path == '/echo' else b'OK')

            def log_message(self, *args):
                pass

        with ThreadingHTTPServer(('127.0.0.1', 0), Handler) as server:
            worker = threading.Thread(target=server.serve_forever, daemon=True)
            worker.start()
            try:
                api = probe.Api(f'http://127.0.0.1:{server.server_port}', 'abc.def.ghi')
                with self.assertRaisesRegex(probe.Failure, 'unexpected HTTP 302'):
                    api.request('Redirect', '/redirect')
                with self.assertRaisesRegex(probe.Failure, 'cacheable'):
                    api.request('Cacheable', '/cacheable')
                with self.assertRaisesRegex(probe.Failure, 'token echoed'):
                    api.request('Echo', '/echo')
                api.request('Public', '/public', private=False)
                api.request('Private', '/private')
                self.assertEqual(visited, [('/redirect', 'Bearer abc.def.ghi'),
                    ('/cacheable', 'Bearer abc.def.ghi'), ('/echo', 'Bearer abc.def.ghi'),
                    ('/public', None), ('/private', 'Bearer abc.def.ghi')])
            finally:
                server.shutdown()
                worker.join(timeout=5)


if __name__ == '__main__':
    unittest.main()
