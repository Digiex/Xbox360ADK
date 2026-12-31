#!/usr/bin/env python3
"""The same update jobs through both of the kit's runners, which have to agree in every step: updater.xex
(native/updater/updater.c, built for the PC: make -C native/updater host) and the managed one (UpdateJob.Run, through
tests/UpdaterCheck's "job" command).

Each case is an app's folder as it is before, a job, how many steps an earlier run counted as done, and what has to be
there afterwards: the files, whether the job finished, and what is left of it in the updater folder.

  python tests/updater_vectors.py --managed tests/UpdaterCheck/bin/Debug/net10.0/UpdaterCheck.dll
                                  --native ~/build/adk-updater/updater-host --wsl Ubuntu-24.04

--wsl runs the native one through wsl.exe, from Windows; without it the native path is run as it is (in WSL: make test).
"""
import argparse
import os
import shutil
import subprocess
import sys
import tempfile

FIRST = 'adk360-job 1\n'
NAME42 = 'n' * 38 + '.txt'
NAME43 = 'n' * 39 + '.txt'


def job(*steps):
    return FIRST + ''.join('\t'.join(step) + '\n' for step in steps)


# name, files before, job, steps counted before, finished, files after, steps counted after a failure, extra
CASES = [
    ('every step', {'default.xex': 'app', 'f1': '1', 'f2': '2', 'f3': '3', 'f5': '5', 'tree/a/b': 'x', 'tree/c': 'y', 'other.xex': 'o'},
     job(('mkdir', 'a/b'), ('move', 'f1', 'a/b/f1'), ('replace', 'f2', 'f3'), ('copy', 'f3', 'c/f4'), ('delete', 'f5'),
         ('mkdir', 'empty'), ('rmdir', 'empty'), ('rmtree', 'tree'), ('launch', 'other.xex')),
     0, True, {'default.xex': 'app', 'a/b/f1': '1', 'f3': '2', 'c/f4': '2', 'other.xex': 'o'}, None, {'launch': 'other.xex'}),
    ('an empty job', {'default.xex': 'app'}, FIRST, 0, True, {'default.xex': 'app'}, None, {}),
    ('mkdir of a folder that is there', {'default.xex': 'app', 'a/x': '1'}, job(('mkdir', 'a')), 0, True,
     {'default.xex': 'app', 'a/x': '1'}, None, {}),
    ('mkdir where a file is', {'default.xex': 'app', 'a': '1'}, job(('mkdir', 'a'), ('delete', 'default.xex')), 0, False,
     {'default.xex': 'app', 'a': '1'}, 0, {}),
    ('move onto a file', {'default.xex': 'app', 'a': '1', 'b': '2'}, job(('delete', 'gone'), ('move', 'a', 'b'), ('delete', 'a')), 0, False,
     {'default.xex': 'app', 'a': '1', 'b': '2'}, 1, {}),
    ('move of nothing to nothing', {'default.xex': 'app'}, job(('move', 'a', 'b')), 0, False, {'default.xex': 'app'}, 0, {}),
    ('move done before', {'default.xex': 'app', 'b': '1'}, job(('move', 'a', 'b')), 0, True, {'default.xex': 'app', 'b': '1'}, None, {}),
    ('move of a folder', {'default.xex': 'app', 'a/x': '1', 'a/y/z': '2'}, job(('move', 'a', 'deep/b')), 0, True,
     {'default.xex': 'app', 'deep/b/x': '1', 'deep/b/y/z': '2'}, None, {}),
    ('replace with nothing there', {'default.xex': 'app', 'a': '1'}, job(('replace', 'a', 'x/b')), 0, True,
     {'default.xex': 'app', 'x/b': '1'}, None, {}),
    ('replace over a folder', {'default.xex': 'app', 'a': '1', 'b/x': '2'}, job(('replace', 'a', 'b')), 0, False,
     {'default.xex': 'app', 'a': '1', 'b/x': '2'}, 0, {}),
    ('copy of nothing', {'default.xex': 'app'}, job(('copy', 'a', 'b')), 0, False, {'default.xex': 'app'}, 0, {}),
    ('copy over a file', {'default.xex': 'app', 'a': 'new and longer', 'b': 'old'}, job(('copy', 'a', 'b')), 0, True,
     {'default.xex': 'app', 'a': 'new and longer', 'b': 'new and longer'}, None, {}),
    ('delete of nothing', {'default.xex': 'app'}, job(('delete', 'a')), 0, True, {'default.xex': 'app'}, None, {}),
    ('delete of a folder', {'default.xex': 'app', 'a/x': '1'}, job(('delete', 'a')), 0, False, {'default.xex': 'app', 'a/x': '1'}, 0, {}),
    ('rmdir of a folder with a file', {'default.xex': 'app', 'a/x': '1'}, job(('rmdir', 'a')), 0, False,
     {'default.xex': 'app', 'a/x': '1'}, 0, {}),
    ('rmdir of nothing', {'default.xex': 'app'}, job(('rmdir', 'a')), 0, True, {'default.xex': 'app'}, None, {}),
    ('rmdir of a file', {'default.xex': 'app', 'a': '1'}, job(('rmdir', 'a')), 0, False, {'default.xex': 'app', 'a': '1'}, 0, {}),
    ('rmtree of nothing and of a file', {'default.xex': 'app', 'a': '1'}, job(('rmtree', 'none'), ('rmtree', 'a')), 0, True,
     {'default.xex': 'app'}, None, {}),
    ('a step that may fail', {'default.xex': 'app', 'a': '1', 'b': '2'},
     job(('?move', 'a', 'b'), ('?rmdir', 'a'), ('move', 'a', 'c')), 0, True, {'default.xex': 'app', 'c': '1', 'b': '2'}, None, {}),
    ('nothing after the step that failed', {'default.xex': 'app', 'a': '1'},
     job(('move', 'a', 'b'), ('move', 'none', 'c'), ('delete', 'b')), 0, False, {'default.xex': 'app', 'b': '1'}, 1, {}),
    ('going on after one step', {'default.xex': 'app', 'b': '1'},
     job(('move', 'none', 'nowhere'), ('move', 'b', 'c')), 1, True, {'default.xex': 'app', 'c': '1'}, None, {}),
    ('going on, with the program named in a step done before', {'default.xex': 'app', 'o.xex': 'o', 'b': '1'},
     job(('launch', 'o.xex'), ('move', 'b', 'c')), 1, True, {'default.xex': 'app', 'o.xex': 'o', 'c': '1'}, None, {'launch': 'o.xex'}),
    ('more counted than there are steps', {'default.xex': 'app', 'a': '1'}, job(('delete', 'a')), 9, True,
     {'default.xex': 'app', 'a': '1'}, None, {}),
    ('comments, empty lines, a byte order mark and carriage returns', {'default.xex': 'app', 'a': '1'},
     '\ufeffadk360-job 1\r\n# a comment\r\n\r\nmove\ta\tb\r\n#delete\tb\r\n', 0, True, {'default.xex': 'app', 'b': '1'}, None, {}),
    ('a name of 42 bytes', {'default.xex': 'app', 'a': '1'}, job(('move', 'a', 'x/' + NAME42)), 0, True,
     {'default.xex': 'app', 'x/' + NAME42: '1'}, None, {}),
    ('a name that is not ASCII', {'default.xex': 'app', 'a': '1'}, job(('move', 'a', 'p\u00e4\u00e4/t\u00f6.txt')), 0, True,
     {'default.xex': 'app', 'p\u00e4\u00e4/t\u00f6.txt': '1'}, None, {}),
]

# Jobs no step of which may be done: each has a good step first, which must not have happened.
for what, line in [
    ('a step nobody knows', 'shred\ta'),
    ('a path above the folder', 'move\ta\t../b'),
    ('a path above the folder, deeper', 'move\ta\tx/../../b'),
    ('a path from the root', 'delete\t/a'),
    ('a path that ends in a slash', 'mkdir\tx/'),
    ('a path with an empty name', 'mkdir\tx//y'),
    ('a path with a backslash', 'move\ta\tx\\b'),
    ('a path with a drive', 'copy\ta\tgame:b'),
    ('a name that is one dot', 'mkdir\tx/./y'),
    ('a name of 43 bytes', 'move\ta\t' + NAME43),
    ('a path too many', 'move\ta\tb\tc'),
    ('a path too many for one', 'delete\ta\tb'),
    ('a path too few', 'move\ta'),
    ('a step with no path', 'delete'),
    ('a mark with no step', '?'),
    ('a step with an empty path', 'delete\t'),
]:
    CASES.append((f'not started: {what}', {'default.xex': 'app', 'a': '1'}, FIRST + 'move\ta\tmoved\n' + line + '\n', 0, False,
                  {'default.xex': 'app', 'a': '1'}, 0, {}))
CASES.append(('not started: the first line is another', {'default.xex': 'app', 'a': '1'}, 'adk360-job 2\nmove\ta\tmoved\n', 0, False,
              {'default.xex': 'app', 'a': '1'}, 0, {}))


def tree(folder):
    found = {}
    for where, folders, files in os.walk(folder):
        relative = os.path.relpath(where, folder).replace(os.sep, '/')
        if relative == 'updater' or relative.startswith('updater/'):
            continue
        for name in files:
            path = name if relative == '.' else relative + '/' + name
            with open(os.path.join(where, name), encoding='utf-8') as file:
                found[path] = file.read()
        if not files and not folders and relative != '.':
            found[relative + '/'] = None
    return found


def run_case(case, runner, command):
    name, before, text, counted, finished, after, counted_after, extra = case
    app = tempfile.mkdtemp(prefix='updvec-')
    try:
        for path, content in before.items():
            full = os.path.join(app, path)
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, 'w', encoding='utf-8', newline='') as file:
                file.write(content)
        updater = os.path.join(app, 'updater')
        os.makedirs(updater)
        with open(os.path.join(updater, 'update.job'), 'w', encoding='utf-8', newline='') as file:
            file.write(text)
        if counted:
            with open(os.path.join(updater, 'update.done'), 'w') as file:
                file.write('.' * counted)
        result = subprocess.run(command(app), capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=120)
        output = result.stdout + result.stderr
        problems = []

        def there(file):
            return os.path.exists(os.path.join(updater, file))

        got = tree(app)
        if got != after:
            problems.append(f'files are {got}, not {after}')
        if there('update.job'):
            problems.append('update.job is still there')
        if finished:
            if not there('update.last') or there('update.failed') or there('update.done'):
                problems.append('a finished job leaves update.last and neither update.failed nor update.done: '
                                + ', '.join(sorted(os.listdir(updater))))
        else:
            if not there('update.failed') or there('update.last'):
                problems.append('a failed job leaves update.failed and no update.last: ' + ', '.join(sorted(os.listdir(updater))))
            done = os.path.getsize(os.path.join(updater, 'update.done')) if there('update.done') else 0
            if done != counted_after:
                problems.append(f'update.done counts {done} steps, not {counted_after}')
        launch = [line for line in output.splitlines() if line.startswith('launch: ')]
        wanted = extra.get('launch', 'default.xex')
        if not launch or not launch[-1].replace('\\', '/').endswith(wanted) or \
                (wanted == 'default.xex' and launch[-1].replace('\\', '/').endswith('o.xex')):
            problems.append(f'it would start {launch[-1][8:] if launch else "nothing"}, not {wanted}')
        if problems:
            print(f'FAIL {runner}: {name}')
            for problem in problems:
                print('     ' + problem)
            print('     ' + output.strip().replace('\n', '\n     '))
        return not problems
    finally:
        shutil.rmtree(app, ignore_errors=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--native', help='updater.c built for the PC (make -C native/updater host)')
    parser.add_argument('--wsl', help='the WSL distribution to run --native in, from Windows')
    parser.add_argument('--managed', help='UpdaterCheck.dll, built for the PC')
    arguments = parser.parse_args()
    runners = []
    if arguments.native:
        def native(app):
            image = os.path.join(app, 'updater', 'updater')
            if arguments.wsl is None:
                return [os.path.expanduser(arguments.native), image]
            full = os.path.abspath(image)
            image = '/mnt/' + full[0].lower() + full[2:].replace('\\', '/')
            return ['wsl.exe', '-d', arguments.wsl, '--exec', 'bash', '-c', f'{arguments.native} "{image}"']
        runners.append(('updater.c', native))
    if arguments.managed:
        runners.append(('UpdateJob.cs', lambda app: ['dotnet', arguments.managed, 'job', app]))
    if not runners:
        parser.error('--native, --managed or both')
    failed = 0
    for runner, command in runners:
        passed = sum(run_case(case, runner, command) for case in CASES)
        failed += len(CASES) - passed
        print(f'{runner}: {passed} of {len(CASES)} jobs as expected')
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
