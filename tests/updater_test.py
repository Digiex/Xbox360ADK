#!/usr/bin/env python3
"""The kit's updater on a PC, through tests/UpdaterCheck's commands: the job the kit plans by itself, a new version's
planner (and the default job when the planner throws or returns a job nobody reads), what the app is told when it
starts, and the release downloader against a stand-in for GitHub on this PC, which redirects the download as GitHub
does. The jobs themselves, step by step, are tests/updater_vectors.py's.

  dotnet build tests/UpdaterCheck/Planner -c Release
  dotnet build tests/UpdaterCheck -c Debug -p:Adk360Package=false
  python tests/updater_test.py [--check tests/UpdaterCheck/bin/Debug/net10.0/UpdaterCheck.dll]
"""
import argparse
import hashlib
import http.server
import io
import json
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
failed = []
count = 0


def check(what, ok, detail=''):
    global count
    count += 1
    if not ok:
        failed.append(what)
    print(('ok   ' if ok else 'FAIL ') + what + ('' if ok or not detail else '\n     ' + str(detail).replace('\n', '\n     ')))


def write(folder, files):
    for path, content in files.items():
        full = os.path.join(folder, path)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, 'wb') as file:
            file.write(content if isinstance(content, bytes) else content.encode())


def tree(folder, skip=('updater',)):
    found = {}
    for where, _, files in os.walk(folder):
        relative = os.path.relpath(where, folder).replace(os.sep, '/')
        if any(relative == s or relative.startswith(s + '/') for s in skip):
            continue
        for name in files:
            with open(os.path.join(where, name), 'rb') as file:
                found[name if relative == '.' else relative + '/' + name] = file.read().decode(errors='replace')
    return found


class Runner:
    def __init__(self, dll):
        self.dll = dll

    def __call__(self, *arguments, keep=None):
        environment = {**os.environ, 'UPDATERCHECK_KEEP': keep or ''}
        result = subprocess.run(['dotnet', self.dll, *arguments], env=environment, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=180)
        lines = (result.stdout + result.stderr).splitlines()
        values = {}
        for line in lines:
            key, colon, value = line.partition(': ')
            if colon and ' ' not in key:
                values[key] = value
        values['text'] = '\n'.join(lines)
        return values


OLD = {'default.xex': 'old program', 'App.dll': 'old app', 'Gone.dll': 'only in the old version', 'Stray.dll': 'in no list',
       'Stray.ni.dll': 'an image made on the console', 'Assets/a.png': 'old a', 'Assets/gone.png': 'gone', 'settings.json': 'mine',
       'old-setting.txt': 'old', 'Data/save.bin': 'kept', 'bak/older.txt': 'from the update before',
       'files.txt': 'App.dll\r\nAssets/a.png\r\nAssets/gone.png\r\ndefault.xex\r\nGone.dll\r\n'}
NEW = {'default.xex': 'new program', 'App.dll': 'new app', 'New.dll': 'new', 'Assets/a.png': 'new a', 'Assets/b/c.png': 'c',
       'files.txt': 'App.dll\r\nAssets/a.png\r\nAssets/b/c.png\r\ndefault.xex\r\nNew.dll\r\nupdater/extra.bin\r\nupdater/updater.xex\r\n',
       'updater/updater.xex': 'the new updater', 'updater/extra.bin': 'something else of the updater folder'}
# What the default job leaves: the new version, the old one in bak, and what neither lists where it was.
AFTER = {'default.xex': 'new program', 'App.dll': 'new app', 'New.dll': 'new', 'Assets/a.png': 'new a', 'Assets/b/c.png': 'c',
         'files.txt': NEW['files.txt'], 'Stray.ni.dll': 'an image made on the console', 'settings.json': 'mine',
         'old-setting.txt': 'old', 'Data/save.bin': 'kept',
         'bak/default.xex': 'old program', 'bak/App.dll': 'old app', 'bak/Gone.dll': 'only in the old version',
         'bak/Stray.dll': 'in no list', 'bak/Assets/a.png': 'old a', 'bak/Assets/gone.png': 'gone', 'bak/files.txt': OLD['files.txt']}


def app_with_update(extra=None):
    app = tempfile.mkdtemp(prefix='updtest-')
    write(app, OLD)
    write(os.path.join(app, '_update'), NEW)
    if extra:
        write(os.path.join(app, '_update'), extra)
    return app


def updater_files(app):
    return sorted(os.listdir(os.path.join(app, 'updater'))) if os.path.isdir(os.path.join(app, 'updater')) else []


def default_job(run):
    app = app_with_update()
    try:
        plan = run('plan', app, '_update')['text'].splitlines()
        check('the default job empties bak first and removes the new version\'s folder last',
              plan[:2] == ['adk360-job 1', 'rmtree\tbak'] and plan[-1] == '?rmtree\t_update', plan)
        check('the default job swaps the program last',
              plan[-3:-1] == ['move\tdefault.xex\tbak/default.xex', 'move\t_update/default.xex\tdefault.xex'], plan[-4:])
        check('the default job leaves the updater folder alone', not any('updater' in line for line in plan), plan)
        result = run('apply', app, '_update')
        check('the update is done in the app', result.get('result') == 'finished', result['text'])
        check('the new version is in place, the old one in bak, and what no list has stays', tree(app) == AFTER, tree(app))
        check('the new updater.xex was brought in, and the job is put away as update.last',
              updater_files(app) == ['extra.bin', 'update.last', 'updater.xex'] and tree(app, skip=())['updater/updater.xex'] == 'the new updater', updater_files(app))
        start = run('start', app)
        check('the next start is told an update finished, and that the version has yet to settle in',
              (start.get('state'), start.get('needs'), start.get('settled')) == ('Finished', 'True', 'False'), start['text'])
        check('the start after that is told nothing', run('start', app).get('state') == 'None')
    finally:
        shutil.rmtree(app, ignore_errors=True)


def planner(run, dll):
    with open(dll, 'rb') as file:
        code = file.read()
    app = app_with_update({'updater/planner.dll': code})
    try:
        result = run('apply', app, '_update', '1.2.3')
        after = dict(AFTER)
        del after['old-setting.txt']
        got = tree(app)
        check('a new version\'s planner is run, with the version before and the platform',
              result.get('result') == 'finished' and os.path.isdir(os.path.join(app, 'planned-from-1.2.3-on-xbox360')), result['text'])
        check('the planner\'s own steps are done with the default job\'s', got == after, got)
        check('the job is run by the new version\'s runner, whose copy goes with the job when it is done',
              'ran-by-the-new-runner' in updater_files(app) and 'update.planner' not in updater_files(app)
              and "run by the new version's runner" in result['text'], result['text'] + str(updater_files(app)))
    finally:
        shutil.rmtree(app, ignore_errors=True)
    for how in 'refuse', 'bad':
        app = app_with_update({'updater/planner.dll': code, how: ''})
        try:
            result = run('apply', app, '_update')
            check(f'a planner that {"throws" if how == "refuse" else "returns a job nobody reads"} leaves the default job',
                  result.get('result') == 'finished' and tree(app) == {**AFTER, how: ''} and 'planner isn\'t used' in result['text'], result['text'])
        finally:
            shutil.rmtree(app, ignore_errors=True)
    app = app_with_update({'updater/planner.dll': code, 'newer': ''})
    try:
        result = run('apply', app, '_update')
        with open(os.path.join(app, 'updater', 'update.job')) as file:
            left = file.read()
        check('a planner\'s job of a newer kind is left whole to the new version\'s updater.xex, and nothing is done here',
              result.get('result') == 'failed' and left == 'adk360-job 2\nswap\tdefault.xex\n' and tree(app)['default.xex'] == 'old program'
              and 'bak/older.txt' in tree(app) and tree(app, skip=())['updater/updater.xex'] == 'the new updater', result['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)
    app = app_with_update({'updater/planner.dll': code, 'newer': ''})
    os.remove(os.path.join(app, '_update', 'updater', 'updater.xex'))
    try:
        result = run('apply', app, '_update')
        check('without an updater.xex of its own to read it, the default job is done instead',
              result.get('result') == 'finished' and tree(app)['default.xex'] == 'new program', result['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)
    app = app_with_update({'updater/planner.dll': code})
    write(app, {'runner-throws': ''})
    try:
        result = run('apply', app, '_update')
        check('a runner that throws leaves the job to this version\'s runner',
              result.get('result') == 'finished' and "runner isn't used" in result['text'] and tree(app)['default.xex'] == 'new program'
              and 'ran-by-the-new-runner' not in updater_files(app), result['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)
    app = app_with_update({'updater/planner.dll': b'not an assembly'})
    try:
        result = run('apply', app, '_update')
        check('a planner that is no assembly leaves the default job', result.get('result') == 'finished' and tree(app) == AFTER, result['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)


def kit_planner(run, dll):
    with open(dll, 'rb') as file:
        code = file.read()
    app = app_with_update({'updater/planner.dll': code})
    try:
        result = run('apply', app, '_update', '1.2.3')
        check('the planner the kit builds plans with the app\'s own part and runs the job itself',
              result.get('result') == 'finished' and os.path.isdir(os.path.join(app, 'kit-planner-from-1.2.3'))
              and "run by the new version's runner" in result['text'] and {k: v for k, v in tree(app).items()} == AFTER, result['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)


def failures(run):
    # A file that can't be moved: its target's folder name is taken by a file.
    app = app_with_update()
    write(app, {'updater/updater.xex': 'the old updater'})
    try:
        os.remove(os.path.join(app, 'Assets', 'a.png'))
        os.remove(os.path.join(app, 'Assets', 'gone.png'))
        os.rmdir(os.path.join(app, 'Assets'))
        write(app, {'Assets': 'a file where the folder was'})
        result = run('apply', app, '_update')
        check('a job that fails with updater.xex there stays as update.job, for updater.xex',
              result.get('result') == 'failed' and 'update.job' in updater_files(app) and 'update.failed' not in updater_files(app),
              result['text'] + '\n' + str(updater_files(app)))
        second = run('apply', app, '_update')
        check('a second update while a job is under way is refused', 'InvalidOperationException' in second.get('error', ''), second['text'])
        states = [run('start', app).get('state') for _ in range(3)]
        check('found unfinished at a start it is Interrupted, twice, then put aside as Failed',
              states == ['Interrupted', 'Interrupted', 'Failed'] and 'update.failed' in updater_files(app), states)
        os.remove(os.path.join(app, 'Assets'))
        again = run('job', app)
        check('with what stopped it gone, the job goes on from where it stopped and finishes',
              again.get('result') == 'finished' and int(again['steps'].split()[2]) > 0 and tree(app)['default.xex'] == 'new program', again['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)
    app = app_with_update()
    try:
        os.remove(os.path.join(app, '_update', 'updater', 'updater.xex'))
        os.remove(os.path.join(app, 'Assets', 'a.png'))
        os.remove(os.path.join(app, 'Assets', 'gone.png'))
        os.rmdir(os.path.join(app, 'Assets'))
        write(app, {'Assets': 'a file where the folder was'})
        result = run('apply', app, '_update')
        check('a job that fails with no updater.xex is put aside as update.failed',
              result.get('result') == 'failed' and 'update.failed' in updater_files(app) and 'update.job' not in updater_files(app), result['text'])
        check('and the next start is told Failed, with the steps done', run('start', app).get('state') == 'Failed')
    finally:
        shutil.rmtree(app, ignore_errors=True)
    # Long names: fine for an app without updater.xex, refused before anything is done for one with it.
    long_name = 'A.Very.Long.Assembly.Name.That.No.Console.Drive.Holds.dll'
    for with_native in False, True:
        app = app_with_update({long_name: 'long'})
        if not with_native:
            os.remove(os.path.join(app, '_update', 'updater', 'updater.xex'))
        try:
            result = run('apply', app, '_update')
            if with_native:
                check('with updater.xex, a name over 42 bytes is refused before anything is done',
                      'FormatException' in result.get('error', '') and tree(app)['default.xex'] == 'old program' and 'bak/older.txt' in tree(app), result['text'])
            else:
                check('without updater.xex, a long name is moved like any other',
                      result.get('result') == 'finished' and tree(app).get(long_name) == 'long', result['text'])
        finally:
            shutil.rmtree(app, ignore_errors=True)


def settling(run, kit):
    with open(kit, 'rb') as file:
        code = file.read()
    # A version that got there by an older updater: no version file, an assembly of the old one left, and things the
    # version's planner clears (tests/UpdaterCheck/UpdatePlanner.cs).
    files = {'default.xex': 'p', 'App.dll': 'a', 'Old.dll': 'left behind', 'App.ni.dll': 'image', 'old-place.txt': 'kept',
             'OldCache/c.bin': 'cache', 'files.txt': 'App.dll\r\ndefault.xex\r\nAssets/x.png\r\n', 'updater/planner.dll': code}
    app = tempfile.mkdtemp(prefix='updtest-')
    try:
        write(app, files)
        start = run('start', app, '2.0.0')
        check('with no version file, a start is told the version has yet to settle in', (start.get('state'), start.get('needs'), start.get('from')) == ('None', 'True', ''), start['text'])
        result = run('settle', app, '2.0.0')
        got = tree(app)
        check('settling in moves an older version\'s assembly into bak and does the planner\'s steps, with its runner',
              result.get('result') == 'finished' and got.get('bak/Old.dll') == 'left behind' and 'Old.dll' not in got and 'App.ni.dll' in got
              and got.get('Data/new-place.txt') == 'kept' and not os.path.exists(os.path.join(app, 'OldCache'))
              and os.path.isdir(os.path.join(app, 'settled-from-nothing')) and "run by the new version's runner" in result['text'], result['text'] + str(got))
        check('it advises a restart, names a listed file that is missing, and writes the version file',
              result.get('restart') == 'True' and "1 files of this version's list aren't there: Assets/x.png" in result['text']
              and 'version' in updater_files(app) and 'update.version' not in updater_files(app), result['text'] + str(updater_files(app)))
        start = run('start', app, '2.0.0')
        write(app, {'Later.dll': 'put there since'})
        again = run('settle', app, '2.0.0')
        check('settled in, a start says so and Settle does nothing', start.get('needs') == 'False' and again.get('result') == 'none' and 'Later.dll' in tree(app), start['text'] + again['text'])
        start = run('start', app, '3.0.0')
        check('another version is told it has yet to settle in, and which one did last', (start.get('needs'), start.get('from')) == ('True', '2.0.0'), start['text'])
        result = run('settle', app, '3.0.0')
        check('its planner is told the version before, and its steps bear being done again',
              result.get('result') == 'finished' and os.path.isdir(os.path.join(app, 'settled-from-2.0.0')) and 'bak/Later.dll' in tree(app), result['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)
    # No planner and nothing stale: settled without a job.
    app = tempfile.mkdtemp(prefix='updtest-')
    try:
        write(app, {'default.xex': 'p', 'App.dll': 'a', 'files.txt': 'App.dll\r\ndefault.xex\r\n'})
        result = run('settle', app, '1.0.0')
        check('with nothing to do, the version file is written and no job made',
              result.get('result') == 'finished' and result.get('steps', '').startswith('0 ') and updater_files(app) == ['version'], result['text'] + str(updater_files(app)))
    finally:
        shutil.rmtree(app, ignore_errors=True)
    # A step the app can't do, with updater.xex there: handed over, and settled when that has finished it.
    app = tempfile.mkdtemp(prefix='updtest-')
    try:
        write(app, {**files, 'bak': 'a file where the folder goes', 'updater/updater.xex': 'the updater'})
        result = run('settle', app, '2.0.0')
        check('a step that fails while settling in is left to updater.xex, and the version is not yet settled',
              result.get('result') == 'failed' and result.get('hands') == 'True' and 'update.job' in updater_files(app)
              and 'update.version' in updater_files(app) and 'version' not in updater_files(app), result['text'] + str(updater_files(app)))
        # As updater.xex leaves it when it has finished the job.
        os.remove(os.path.join(app, 'updater', 'update.done')) if os.path.exists(os.path.join(app, 'updater', 'update.done')) else None
        os.rename(os.path.join(app, 'updater', 'update.job'), os.path.join(app, 'updater', 'update.last'))
        start = run('start', app, '2.0.0')
        check('the start after updater.xex finished it is told the version settled in',
              (start.get('state'), start.get('settled'), start.get('needs')) == ('Finished', 'True', 'False'), start['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)
    # A planner that can't be used: the kit's own steps alone.
    app = tempfile.mkdtemp(prefix='updtest-')
    try:
        write(app, {**files, 'updater/planner.dll': b'not an assembly'})
        result = run('settle', app, '2.0.0')
        check('a planner that can\'t be loaded leaves the kit\'s own steps', result.get('result') == 'finished' and 'bak/Old.dll' in tree(app)
              and 'old-place.txt' in tree(app) and "isn't used to settle in" in result['text'], result['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)


def as_pc_app(run):
    long_name = 'A.Very.Long.Assembly.Name.That.No.Console.Drive.Holds.dll'
    app = app_with_update({long_name: 'long'})
    write(app, {'updater/updater.xex': 'in the output folder, as a build leaves it', 'Plugin.Mine.dll': 'the app put it there'})
    try:
        plan = run('desktop', 'plan', app, '_update', keep='Plugin.')['text']
        check('an assembly the app says it keeps is in no job', 'Plugin.Mine.dll' not in plan and 'Stray.dll' in plan, plan)
        result = run('desktop', 'apply', app, '_update', keep='Plugin.')
        got = tree(app)
        check('as an app on a PC, long names are moved though updater.xex is in the folder',
              result.get('result') == 'finished' and got.get(long_name) == 'long' and got.get('Plugin.Mine.dll') == 'the app put it there', result['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)
    app = app_with_update()
    write(app, {'updater/updater.xex': 'in the output folder'})
    try:
        os.remove(os.path.join(app, 'Assets', 'a.png'))
        os.remove(os.path.join(app, 'Assets', 'gone.png'))
        os.rmdir(os.path.join(app, 'Assets'))
        write(app, {'Assets': 'a file where the folder was'})
        result = run('desktop', 'apply', app, '_update')
        check('as an app on a PC, a job that fails is put aside: there is nothing to hand it to',
              result.get('result') == 'failed' and 'update.failed' in updater_files(app) and 'update.job' not in updater_files(app), result['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)
    app = tempfile.mkdtemp(prefix='updtest-')
    try:
        write(app, {'default.xex': 'p', 'App.dll': 'a', 'Old.dll': 'left', 'Plugin.Mine.dll': 'kept', 'files.txt': 'App.dll\r\ndefault.xex\r\n'})
        result = run('settle', app, '1.0.0', keep='Plugin.')
        check('settling in leaves an assembly the app says it keeps', result.get('result') == 'finished' and 'bak/Old.dll' in tree(app) and 'Plugin.Mine.dll' in tree(app), result['text'])
    finally:
        shutil.rmtree(app, ignore_errors=True)


def downloader(run):
    package = io.BytesIO()
    with zipfile.ZipFile(package, 'w', zipfile.ZIP_DEFLATED) as archive:
        archive.writestr('default.xex', 'new program')
        archive.writestr('Assets/', '')
        archive.writestr('Assets/a.png', 'new a' * 5000)
    data = package.getvalue()
    outside = io.BytesIO()
    with zipfile.ZipFile(outside, 'w') as archive:
        archive.writestr('fine.txt', 'x')
        archive.writestr('../outside.txt', 'x')
    asked = []

    def release(tag, name, body, sha=None, pre=False, size=None):
        return {'tag_name': tag, 'prerelease': pre, 'body': 'notes', 'assets': [
            {'name': 'Source code.zip', 'size': 1, 'browser_download_url': f'http://127.0.0.1:{port}/none'},
            {'name': name, 'size': len(body) if size is None else size, 'browser_download_url': f'http://127.0.0.1:{port}/download/{tag}/My%20App-Xbox360.zip',
             **({'digest': 'sha256:' + sha} if sha else {})}]}

    good = hashlib.sha256(data).hexdigest()

    class Handler(http.server.BaseHTTPRequestHandler):
        def log_message(self, *arguments):
            pass

        def send(self, status, body, kind='application/json', headers=()):
            self.send_response(status)
            self.send_header('Content-Type', kind)
            self.send_header('Content-Length', str(len(body)))
            for key, value in headers:
                self.send_header(key, value)
            self.end_headers()
            self.wfile.write(body)

        def do_GET(self):
            asked.append((self.path, self.headers.get('User-Agent')))
            if not self.headers.get('User-Agent'):
                return self.send(403, b'{}')
            releases = {
                'v2.0.0': release('v2.0.0', 'MyApp-2.0.0-Xbox360.zip', data, good),
                'v2.1.0-beta.1': release('v2.1.0-beta.1', 'MyApp-2.1.0-Xbox360.zip', data, good, pre=True),
                'v3.0.0': release('v3.0.0', 'MyApp-3.0.0-Xbox360.zip', data, '0' * 64),
                'v3.1.0': release('v3.1.0', 'MyApp-3.1.0-Xbox360.zip', data, None, size=len(data) + 1),
                'v3.2.0': release('v3.2.0', 'MyApp-3.2.0-Xbox360.zip', outside.getvalue()),
            }
            if self.path == '/repos/me/app/releases/latest':
                return self.send(200, json.dumps(releases['v2.0.0']).encode())
            if self.path.startswith('/repos/me/app/releases?'):
                return self.send(200, json.dumps(list(releases.values())[:2]).encode())
            if self.path.startswith('/repos/me/app/releases/tags/'):
                tag = self.path.rsplit('/', 1)[1]
                return self.send(200, json.dumps(releases[tag]).encode()) if tag in releases else self.send(404, b'{}')
            if self.path.startswith('/download/'):
                # As GitHub: the file is somewhere else, at an address with an escaped space and a query.
                tag = self.path.split('/')[2]
                return self.send(302, b'', headers=[('Location', f'http://127.0.0.1:{port}/storage/{tag}/My%20App.zip?sig=a%2Fb')])
            if self.path.startswith('/storage/') and self.path.endswith('/My%20App.zip?sig=a%2Fb'):
                tag = self.path.split('/')[2]
                return self.send(200, outside.getvalue() if tag == 'v3.2.0' else data, 'application/octet-stream')
            self.send(404, b'{}')

    server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), Handler)
    port = server.server_address[1]
    threading.Thread(target=server.serve_forever, daemon=True).start()
    api = f'http://127.0.0.1:{port}'
    work = tempfile.mkdtemp(prefix='updtest-')
    zip_path, folder = os.path.join(work, 'u.zip'), os.path.join(work, '_update')
    try:
        result = run('fetch', api, 'me/app', '-Xbox360.zip', zip_path, folder)
        check('the latest release is found, by the name of its file, with its version, size and SHA-256',
              result.get('release') == f'v2.0.0 2.0.0 MyApp-2.0.0-Xbox360.zip {len(data)} {good}', result['text'])
        check('its file is downloaded through the redirect and unpacked',
              result.get('downloaded') == str(len(data)) and tree(folder, skip=()) == {'default.xex': 'new program', 'Assets/a.png': 'new a' * 5000}, result['text'])
        check('every request names a client and no user', all(agent == 'Adk360-Updater/1' for _, agent in asked), asked)
        result = run('fetch', api, 'me/app', 'pre-Xbox360.zip', zip_path, folder)
        check('nothing fits a name no file has', result.get('release') == 'none', result['text'])
        result = run('fetch', api, 'me/app', '-Xbox360.zip', zip_path, folder, 'v2.1.0-beta.1')
        check('a release is found by its tag, a pre-release too', result.get('release', '').startswith('v2.1.0-beta.1 2.1.0 '), result['text'])
        result = run('fetch', api, 'me/app', '-Xbox360.zip', zip_path, folder, 'v9.9.9')
        check('a tag there is no release for gives none', result.get('release') == 'none', result['text'])
        for tag, what in ('v3.0.0', 'with another SHA-256'), ('v3.1.0', 'of another size'):
            result = run('fetch', api, 'me/app', '-Xbox360.zip', zip_path, folder, tag)
            check(f'a file {what} than the release says is refused, and not kept',
                  'InvalidDataException' in result.get('error', '') and not os.path.exists(zip_path), result['text'])
        result = run('fetch', api, 'me/app', '-Xbox360.zip', zip_path, folder, 'v3.2.0')
        check('a zip with a file outside its folder is refused whole',
              'InvalidDataException' in result.get('error', '') and not os.path.exists(folder) and not os.path.exists(os.path.join(work, 'outside.txt')), result['text'])
    finally:
        server.shutdown()
        shutil.rmtree(work, ignore_errors=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--check', default=os.path.join(HERE, 'UpdaterCheck', 'bin', 'Debug', 'net10.0', 'UpdaterCheck.dll'))
    parser.add_argument('--planner', default=os.path.join(HERE, 'UpdaterCheck', 'Planner', 'bin', 'Release', 'net10.0', 'planner.dll'))
    arguments = parser.parse_args()
    run = Runner(arguments.check)
    default_job(run)
    planner(run, arguments.planner)
    kit_planner(run, os.path.join(os.path.dirname(arguments.check), 'updater', 'planner.dll'))
    failures(run)
    settling(run, os.path.join(os.path.dirname(arguments.check), 'updater', 'planner.dll'))
    as_pc_app(run)
    downloader(run)
    print(f'{count} checks, {len(failed)} failed')
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
