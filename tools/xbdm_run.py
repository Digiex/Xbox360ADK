"""Runs an app's package on a console with XBDM (a devkit, or an RGH console
with DashLaunch's XBDM) and brings back its log and output.

    python xbdm_run.py HOST PACKAGE REMOTE OUTDIR [--timeout S] [--fetch out]

PACKAGE's default.xex must already suit the console (on a devkit, converted
with xextool -r a -m d: tools/Run-OnDevkit.ps1 does it). Every file of
PACKAGE except *.log is sent to REMOTE (such as HDD:\\Apps\\HelloApp); the
--fetch folder is emptied there. The console is rebooted first (a running
title holds its files) and again to start the app at once. The run ends when
the app's default.log holds an "exit: status" line (the host writes it as the
app ends) or after --timeout seconds. default.log, the console's debug output
(debug.txt) and the --fetch folder's files are copied to OUTDIR.
"""
import argparse
import os
import re
import socket
import threading
import time

PORT = 730
DASHBOARDS = {'dash.xex', 'xshell.xex'}


class Xbdm:
    def __init__(self, host, timeout=30):
        self.sock = socket.create_connection((host, PORT), timeout=timeout)
        self.file = self.sock.makefile('rb')
        self.expect(self.line(), '201')

    def line(self):
        data = self.file.readline()
        if not data:
            raise IOError('XBDM closed the connection')
        return data.decode('latin-1').rstrip('\r\n')

    @staticmethod
    def expect(response, *codes):
        if response[:3] not in codes:
            raise IOError('XBDM: ' + response)
        return response

    def command(self, text, *codes):
        self.sock.sendall((text + '\r\n').encode('latin-1'))
        return self.expect(self.line(), *(codes or ('200',)))

    def multiline(self, text):
        self.command(text, '202')
        lines = []
        while True:
            line = self.line()
            if line == '.':
                return lines
            lines.append(line)

    def send_file(self, remote, data):
        self.command('sendfile name="%s" length=0x%x' % (remote, len(data)), '204')
        self.sock.sendall(data)
        self.expect(self.line(), '200')

    def get_file(self, remote):
        self.sock.sendall(('getfile name="%s"\r\n' % remote).encode('latin-1'))
        if not self.line().startswith('203'):
            return None
        size = int.from_bytes(self.read_exact(4), 'little')
        return self.read_exact(size)

    def read_exact(self, n):
        data = b''
        while len(data) < n:
            chunk = self.file.read(n - len(data))
            if not chunk:
                raise IOError('XBDM closed the connection')
            data += chunk
        return data

    def mkdir(self, remote):
        self.command('mkdir name="%s"' % remote, '200', '410')

    def delete(self, remote):
        self.command('delete name="%s"' % remote, '200', '402')

    def list(self, remote):
        try:
            lines = self.multiline('dirlist name="%s"' % remote)
        except IOError:
            return []
        return [re.search(r'name="([^"]*)"', l).group(1) for l in lines]

    def running_title(self):
        try:
            for line in self.multiline('xbeinfo running'):
                if line.startswith('name="'):
                    return line[6:-1]
        except IOError:
            pass
        return None


def wait_for(host, seconds=120):
    """A connection once XBDM answers again, after a reboot."""
    end = time.time() + seconds
    while True:
        try:
            return Xbdm(host, timeout=5)
        except (IOError, OSError):
            if time.time() > end:
                raise
            time.sleep(2)


def debug_listener(host, out_path, stop):
    """Writes the console's debug output (DbgPrint) to out_path until stop."""
    with open(out_path, 'w', encoding='utf-8') as out:
        while not stop.is_set():
            try:
                x = Xbdm(host, timeout=5)
                x.command('notify', '205')
                x.sock.settimeout(1)
                while not stop.is_set():
                    try:
                        line = x.line()
                    except socket.timeout:
                        continue
                    if line.startswith('debugstr '):
                        m = re.search(r'string=(.*)$', line)
                        line = m.group(1) if m else line
                    out.write('%.1f %s\n' % (time.time(), line))
                    out.flush()
            except (IOError, OSError):
                time.sleep(1)


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument('host')
    p.add_argument('package')
    p.add_argument('remote')
    p.add_argument('outdir')
    p.add_argument('--timeout', type=float, default=300)
    p.add_argument('--fetch', default='out')
    a = p.parse_args()
    root = a.remote.rstrip('\\')
    os.makedirs(a.outdir, exist_ok=True)

    x = wait_for(a.host)
    running = x.running_title()
    print('running: %s' % running, flush=True)
    at_dashboard = bool(running) and running.replace('/', '\\').rsplit('\\', 1)[-1].lower() in DASHBOARDS
    if not at_dashboard:
        x.command('reboot', '200')
        time.sleep(5)
        x = wait_for(a.host)
    # XBDM takes longer than wait_for's 5 s to answer a large file's upload.
    x.sock.settimeout(600)
    parts = root.split('\\')
    for i in range(2, len(parts) + 1):
        x.mkdir('\\'.join(parts[:i]))
    sent = 0
    for folder, dirs, files in os.walk(a.package):
        rel = os.path.relpath(folder, a.package)
        remote = root if rel == '.' else root + '\\' + rel.replace(os.sep, '\\')
        if rel != '.':
            x.mkdir(remote)
        if rel.split(os.sep)[0] == a.fetch:
            for name in x.list(remote):
                x.delete(remote + '\\' + name)
            continue
        for name in sorted(files):
            if name.lower().endswith('.log'):
                continue
            if len(name) > 42:
                # FATX names stop at 42 characters; XBDM answers 412.
                print('SKIPPED, name over 42 characters: %s' % name, flush=True)
                continue
            with open(os.path.join(folder, name), 'rb') as f:
                x.send_file(remote + '\\' + name, f.read())
            sent += 1
    x.mkdir(root + '\\' + a.fetch)
    try:
        x.delete(root + '\\default.log')
    except IOError:
        pass
    print('sent %d files to %s' % (sent, root), flush=True)
    # Started a minute or more after a reboot, a title at 1080p output kept the TV black; started straight after one,
    # it showed. So reboot again and start it at once.
    Xbdm(a.host).command('reboot', '200')
    time.sleep(5)
    wait_for(a.host)

    stop = threading.Event()
    t = threading.Thread(target=debug_listener, args=(a.host, os.path.join(a.outdir, 'debug.txt'), stop), daemon=True)
    t.start()
    time.sleep(1)
    Xbdm(a.host).command('magicboot title="%s\\default.xex" directory="%s"' % (root, root), '200')
    print('started', time.strftime('%H:%M:%S'), flush=True)

    end = time.time() + a.timeout
    log = None
    while time.time() < end:
        time.sleep(5)
        try:
            log = Xbdm(a.host, timeout=10).get_file(root + '\\default.log')
        except (IOError, OSError):
            continue
        if log and b'exit: status' in log:
            break
    stop.set()
    if log is None:
        print('no log fetched')
        return 1
    with open(os.path.join(a.outdir, 'default.log'), 'wb') as f:
        f.write(log)
    print('finished' if b'exit: status' in log else 'still running after %d s; the log so far' % a.timeout)
    x = Xbdm(a.host, timeout=60)
    os.makedirs(os.path.join(a.outdir, a.fetch), exist_ok=True)
    for name in x.list(root + '\\' + a.fetch):
        data = x.get_file(root + '\\' + a.fetch + '\\' + name)
        if data is not None:
            with open(os.path.join(a.outdir, a.fetch, name), 'wb') as f:
                f.write(data)
            print('fetched %s (%d bytes)' % (name, len(data)))
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
