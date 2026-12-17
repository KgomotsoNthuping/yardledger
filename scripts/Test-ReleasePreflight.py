import json
from pathlib import Path
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent.parent


def git(*args, input_data=None, allowed=(0,)):
    result = subprocess.run(['git', *args], cwd=ROOT, input=input_data, capture_output=True)
    if result.returncode not in allowed:
        raise RuntimeError('Git command failed: ' + args[0])
    return result.stdout


def check_locks(projects, framework):
    problems = []
    for project in projects:
        name = project.relative_to(ROOT).as_posix()
        declarations = {}
        for reference in ET.parse(project).findall('.//PackageReference'):
            package, version = reference.get('Include'), reference.get('Version', '')
            match = re.fullmatch(r'\[([^,\[\]\s]+)\]', version)
            if not package or not match or package.casefold() in declarations:
                problems.append(f'{name}: invalid, duplicate or unpinned direct package reference')
                continue
            declarations[package.casefold()] = (package, match[1])
        lock = project.with_name('packages.lock.json')
        entries = json.loads(lock.read_text(encoding='utf-8'))['dependencies'][framework]
        direct = {key.casefold(): value for key, value in entries.items() if value.get('type') == 'Direct'}
        for key, (package, version) in declarations.items():
            entry = direct.get(key)
            if not entry or entry.get('resolved') != version or entry.get('requested', '').replace(' ', '') not in (f'[{version}]', f'[{version},{version}]') or not entry.get('contentHash'):
                problems.append(f'{name}: lock refresh required for {package} {version}')
        for key in direct.keys() - declarations.keys():
            problems.append(f'{name}: obsolete direct lock entry {key}')
    return problems


def main():
    try:
        if git('status', '--porcelain=v1', '--untracked-files=all'):
            print('FAIL: checkout is not clean; commit reviewed changes before running release preflight.')
            return 1
        tracked = git('ls-files', '-z')
        paths = [Path(p.decode('utf-8')) for p in tracked.split(b'\0') if p]
        ignored = git('check-ignore', '--no-index', '-z', '--stdin', input_data=tracked, allowed=(0, 1))
        problems = []
        if ignored:
            problems.append('Tracked files match repository ignore rules; review them privately.')
        if any(path.name.casefold() == 'agents.md' for path in paths):
            problems.append('Unexpected AGENTS.md in tracked source.')
        if any(path.name == 'packages.lock.json' and not (ROOT / path).is_file() for path in paths):
            problems.append('A tracked lock file is missing.')
        framework = ET.parse(ROOT / 'Directory.Build.props').findtext('.//TargetFramework')
        projects = [ROOT / path for path in paths if path.suffix == '.csproj']
        if not framework or not projects:
            raise ValueError('Expected solution projects are missing.')
        for project in projects:
            if project.with_name('packages.lock.json').relative_to(ROOT) not in paths:
                problems.append(f'{project.relative_to(ROOT)}: lock file is not tracked')
        problems.extend(check_locks(projects, framework))
        if problems:
            for problem in problems:
                print('FAIL: ' + problem)
            return 1
        print(f'PASS: clean checkout, tracked-path hygiene and direct package lock consistency ({len(projects)} projects).')
        print('This static check is not locked restore, secret scanning, build, CI or hosted verification.')
        return 0
    except (OSError, RuntimeError, ValueError, KeyError, TypeError, ET.ParseError):
        print('FAIL: unable to inspect release metadata.', file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())
