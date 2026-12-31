#!/usr/bin/env python3
"""Plays made-up files through mediatest and checks what it says: run.py MEDIATEST FFMPEG WORKDIR [name ...].

FFMPEG is an ffmpeg with the encoders the files need (mpeg4, aac, ac3, wmv2, the subtitle ones); WORKDIR is where the files go,
made once. With names, only those tests.
"""
import http.server
import os
import re
import shutil
import struct
import subprocess
import sys
import threading
import time
import zlib

MEDIATEST, WORK = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[3])
FFMPEG = os.path.abspath(shutil.which(sys.argv[2]) or sys.argv[2])
ONLY = sys.argv[4:]
tests = []
failures = []


def test(f):
    tests.append(f)
    return f


def ffmpeg(*args):
    subprocess.run([FFMPEG, '-hide_banner', '-loglevel', 'error', '-y', *args], cwd=WORK, check=True)


def write(name, data):
    with open(os.path.join(WORK, name), 'wb') as f:
        f.write(data if isinstance(data, bytes) else data.encode())


def play(*args, timeout=90):
    """mediatest's answers: its lines, and how long it took."""
    r = subprocess.run([MEDIATEST, *args], cwd=WORK, stdin=subprocess.DEVNULL, capture_output=True, timeout=timeout)
    out, err = r.stdout.decode(errors='replace'), r.stderr.decode(errors='replace')
    if 'ERROR: ' in err or 'runtime error' in err or r.returncode not in (0, 1):
        check(False, f'mediatest failed ({r.returncode})')
    play.log = out + err
    return out


def check(ok, what, *more):
    print(('  ok    ' if ok else '  FAIL  ') + what + (f'  ({", ".join(map(str, more))})' if more else ''))
    if not ok:
        failures.append(what)
        lines = getattr(play, 'log', '').splitlines()
        print(*('        ' + a for a, b in zip(lines, [None, *lines]) if a != b), sep='\n')


def numbers(pattern, out):
    return [tuple(float(x) for x in (m if isinstance(m, tuple) else (m,))) for m in re.findall(pattern, out)]


def tones(out):
    return [round(t[0]) for t in numbers(r'tone (\d+)', out)]


def near(value, wanted, by):
    return abs(value - wanted) <= by


# The files.

def sup_segment(pts, kind, body):
    return b'PG' + struct.pack('>IIBH', pts, 0, kind, len(body)) + body


def sup_picture(ms, number, x, y, w, h, colour):
    """A PGS display set: one object, a filled box with a border, or none (w 0)."""
    pts = ms * 90
    objects = 1 if w else 0
    pcs = struct.pack('>HHBHBBBB', 1920, 1080, 0x10, number, 0x80 if w else 0, 0, 0, objects)
    if w:
        pcs += struct.pack('>HBBHH', 0, 0, 0, x, y)
    out = sup_segment(pts, 0x16, pcs)
    out += sup_segment(pts, 0x17, struct.pack('>BBHHHH', 1, 0, x, y, max(w, 8), max(h, 8)))
    if w:
        palette = b'\0\0' + bytes([1, 16, 128, 128, 255]) + bytes([2, *colour, 128])
        out += sup_segment(pts, 0x14, palette)
        rows = b''
        for row in range(h):
            if row in (0, h - 1):
                rows += b'\0' + bytes([0xC0 | w >> 8, w & 255, 1]) + b'\0\0'
            else:
                rows += b'\1' + b'\0' + bytes([0xC0 | (w - 2) >> 8, (w - 2) & 255, 2]) + b'\1' + b'\0\0'
        out += sup_segment(pts, 0x15, struct.pack('>HBB', 0, 0, 0xC0) + (len(rows) + 4).to_bytes(3, 'big') +
                           struct.pack('>HH', w, h) + rows)
    return out + sup_segment(pts, 0x80, b'')


def ebml(ident, body):
    ident = bytes.fromhex(ident)
    return ident + (0x0100000000000000 | len(body)).to_bytes(8, 'big') + body


def matroska_zlib(lines):
    """A Matroska file of one subtitle track, its packets compressed with zlib, as mkvmerge once made them."""
    def number(n):
        return n.to_bytes(4, 'big')
    encoding = ebml('6D80', ebml('6240', ebml('5034', ebml('4254', b'\0'))))
    track = ebml('AE', ebml('D7', b'\1') + ebml('73C5', b'\1') + ebml('83', b'\x11') + ebml('86', b'S_TEXT/UTF8') +
                 ebml('22B59C', b'fin') + encoding)
    blocks = b''.join(ebml('A0', ebml('A1', b'\x81' + struct.pack('>hB', start, 0) + zlib.compress(text.encode())) +
                           ebml('9B', number(length))) for start, length, text in lines)
    return (ebml('1A45DFA3', ebml('4282', b'matroska') + ebml('4287', b'\4') + ebml('4285', b'\2')) +
            ebml('18538067', ebml('1549A966', ebml('2AD7B1', number(1000000))) + ebml('1654AE6B', track) +
                 ebml('1F43B675', ebml('E7', b'\0') + blocks)))


def asf_protected(name):
    """A WMV with the header object that protected ones have (only that: its streams aren't encrypted)."""
    with open(os.path.join(WORK, name), 'rb') as f:
        data = f.read()
    strings = [b'secret', b'DRM\0', b'key\0', b'http://example.invalid/\0']
    body = b''.join(struct.pack('<I', len(s)) + s for s in strings)
    obj = bytes.fromhex('FBB3112223BDD211B4B700A0C955FC6E') + struct.pack('<Q', 24 + len(body)) + body
    size, count = struct.unpack_from('<QI', data, 16)
    return data[:16] + struct.pack('<QI', size + len(obj), count + 1) + data[28:30] + obj + data[30:]


def make_files():
    os.makedirs(WORK, exist_ok=True)
    if os.path.exists(os.path.join(WORK, 'made')):
        return
    write('en.srt', '1\n00:00:01,000 --> 00:00:03,000\nFirst line\nand <i>second</i>\n\n'
                    '2\n00:00:04,000 --> 00:00:06,000\nAnother\n\n3\n00:00:10,000 --> 00:00:28,000\nA long one\n')
    write('forced.srt', '1\n00:00:02,000 --> 00:00:04,000\nPakotettu\n')
    write('latin.fi.srt', '1\n00:00:01,000 --> 00:00:20,000\nH\u00e4m\u00e4r\u00e4 \u201cy\u00f6\u201d\n'.encode('cp1252'))
    write('utf16.sv.srt', b'\xff\xfe' + '1\n00:00:01,000 --> 00:00:20,000\n\u00c5 \u4f60\n'.encode('utf-16-le'))
    write('side.forced.en.vtt', 'WEBVTT\n\n00:01.000 --> 00:20.000\n<i>Beside</i> &amp; it\n')
    write('fi.ass', '[Script Info]\nScriptType: v4.00+\n\n[V4+ Styles]\n'
          'Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, '
          'Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, '
          'MarginR, MarginV, Encoding\n'
          'Style: Default,Arial,20,&H00FFFFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,2,2,10,10,10,1\n\n'
          '[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n'
          'Dialogue: 0,0:00:01.00,0:00:03.00,Default,,0,0,0,,{\\an8\\i1}Ylh\u00e4\u00e4ll\u00e4{\\i0}, pilkku\\N{\\b1}toinen{\\r}\n'
          'Dialogue: 0,0:00:02.00,0:00:05.00,Default,,0,0,0,,{\\p1}m 0 0 l 100 0 100 100{\\p0}P\u00e4\u00e4ll\u00e4\n'
          'Dialogue: 0,0:00:10.00,0:00:28.00,Default,,0,0,0,,Pitk\u00e4\\hrivi\n')
    write('boxes.sup', sup_picture(1000, 1, 600, 900, 700, 80, (200, 128, 128)) +
          sup_picture(3000, 2, 0, 0, 0, 0, None) +
          sup_picture(4000, 3, 700, 100, 300, 60, (100, 90, 240)) +
          sup_picture(6000, 4, 800, 900, 320, 64, (235, 128, 128)) + sup_picture(20000, 5, 0, 0, 0, 0, None))
    write('zlib.fi.mks', matroska_zlib([(1000, 2000, 'Pakattu teksti'), (4000, 2000, 'Toinen')]))
    video = ['-f', 'lavfi', '-i', 'testsrc2=s=640x352:r=25:d=30']
    sines = [a for hz in (440, 880, 1760) for a in ('-f', 'lavfi', '-i', f'sine={hz}:d=30:r=48000')]
    tracks = ['-map', '0:v', '-map', '1:a', '-map', '2:a', '-map', '3:a']
    ffmpeg(*video, *sines, '-i', 'en.srt', '-i', 'fi.ass', '-i', 'forced.srt', '-i', 'boxes.sup', *tracks,
           '-map', '4', '-map', '5', '-map', '6', '-map', '7', '-c:v', 'mpeg4', '-g', '50', '-b:v', '2M', '-c:a', 'ac3',
           '-c:s', 'copy', '-metadata:s:a:0', 'language=eng', '-metadata:s:a:1', 'language=fin',
           '-metadata:s:a:2', 'language=fin', '-metadata:s:a:2', 'title=Kommentit',
           '-disposition:a:0', 'default', '-disposition:a:1', '0', '-disposition:a:2', 'comment',
           '-metadata:s:s:0', 'language=eng', '-metadata:s:s:1', 'language=fin', '-metadata:s:s:2', 'language=fin',
           '-disposition:s:2', 'forced', '-metadata:s:s:2', 'title=Vain\tvieraat', '-metadata:s:s:3', 'language=ger',
           '-disposition:s:0', '0', '-disposition:s:1', '0', '-disposition:s:3', '0', 'many.mkv')
    ffmpeg(*video, *sines[:8], '-i', 'en.srt', '-map', '0:v', '-map', '1:a', '-map', '2:a', '-map', '3', '-c:v', 'mpeg4',
           '-b:v', '1M', '-c:a', 'aac', '-c:s', 'mov_text', '-movflags', 'faststart', '-metadata:s:a:0', 'language=eng',
           '-metadata:s:a:1', 'language=swe', 'text.mp4')
    for codec, name in (('dvdsub', 'dvd.mkv'), ('dvbsub', 'dvb.ts')):
        ffmpeg(*video, *sines[:4], '-fix_sub_duration', '-i', 'boxes.sup', '-map', '0:v', '-map', '1:a', '-map', '2',
               '-c:v', 'mpeg2video',
               '-b:v', '2M', '-c:a', 'ac3', '-c:s', codec, '-t', '15', name)
    ffmpeg('-f', 'lavfi', '-i', 'testsrc2=s=720x576:r=25:d=4', '-vf', 'setsar=64/45', '-c:v', 'mpeg2video', '-b:v', '2M',
           'wide.ts')
    ffmpeg('-f', 'lavfi', '-i', 'testsrc2=s=720x576:r=25:d=4', '-vf', 'setsar=16/15', '-c:v', 'mpeg2video', '-b:v', '2M',
           'narrow.ts')
    with open(os.path.join(WORK, 'wide.ts'), 'rb') as a, open(os.path.join(WORK, 'narrow.ts'), 'rb') as b:
        write('change.ts', a.read() + b.read())
    ffmpeg(*video, *sines[:4], '-map', '0:v', '-map', '1:a', '-c:v', 'mpeg4', '-c:a', 'aac', '-t', '5',
           '-encryption_scheme', 'cenc-aes-ctr', '-encryption_key', '00112233445566778899aabbccddeeff',
           '-encryption_kid', '00112233445566778899aabbccddeeff', 'protected.mp4')
    ffmpeg(*video, *sines[:4], '-map', '0:v', '-map', '1:a', '-c:v', 'wmv2', '-b:v', '1M', '-c:a', 'wmav2', '-t', '5',
           'plain.wmv')
    write('protected.wmv', asf_protected('plain.wmv'))
    ffmpeg('-f', 'lavfi', '-i', 'testsrc2=s=300x300:d=1:r=1', '-frames:v', '1', 'cover.jpg')
    ffmpeg(*sines[:4], '-i', 'cover.jpg', '-map', '0', '-map', '1', '-c:a', 'flac', '-c:v', 'copy',
           '-disposition:v', 'attached_pic', 'cover.flac')
    os.makedirs(os.path.join(WORK, 'hls'), exist_ok=True)
    ffmpeg(*video, *sines[:8], '-map', '0:v', '-map', '1:a', '-map', '2:a', '-c:v', 'mpeg2video', '-g', '50', '-b:v', '1M',
           '-c:a', 'aac', '-f', 'hls', '-hls_time', '2', '-hls_playlist_type', 'vod', '-master_pl_name', 'all.m3u8',
           '-var_stream_map', 'a:0,agroup:s,language:eng,name:english,default:yes a:1,agroup:s,language:fin,name:suomi '
           'v:0,agroup:s,name:video', 'hls/%v.m3u8')
    with open(os.path.join(WORK, 'hls', 'all.m3u8')) as f:
        master = f.read()
    write('hls/subs.m3u8', master.replace('#EXT-X-STREAM-INF:', '#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID="t",NAME="Suomi",'
          'LANGUAGE="fi",FORCED=NO,URI="text.m3u8"\n#EXT-X-STREAM-INF:SUBTITLES="t",', 1))
    write('hls/text.m3u8', '#EXTM3U\n#EXT-X-TARGETDURATION:15\n#EXT-X-PLAYLIST-TYPE:VOD\n#EXTINF:15,\ntext0.vtt\n'
          '#EXTINF:15,\ntext1.vtt\n#EXT-X-ENDLIST\n')
    write('hls/text0.vtt', 'WEBVTT\n\n00:01.000 --> 00:14.000\nAlku\n')
    write('hls/text1.vtt', 'WEBVTT\n\n00:16.000 --> 00:29.000\nLoppu\n')
    write('made', '')


# A server that can also stop answering.

class Handler(http.server.BaseHTTPRequestHandler):
    protocol_version = 'HTTP/1.1'
    agents, dropped, requests = set(), set(), []

    def log_message(self, *args):
        pass

    def do_GET(self):
        self.agents.add(self.headers.get('User-Agent'))
        kind, _, name = self.path.lstrip('/').partition('/')
        self.requests.append((time.monotonic(), self.path, self.headers.get('Range')))
        if kind == 'silent':
            time.sleep(60)
            return
        try:
            with open(os.path.join(WORK, name), 'rb') as f:
                data = f.read()
        except OSError:
            self.send_error(404)
            return
        size, start, end = len(data), 0, len(data)
        ranged = re.match(r'bytes=(\d+)-(\d*)', self.headers.get('Range') or '')
        if ranged:
            start = int(ranged[1])
            end = int(ranged[2]) + 1 if ranged[2] else size
        self.send_response(206 if ranged else 200)
        self.send_header('Accept-Ranges', 'bytes')
        self.send_header('Content-Length', str(end - start))
        if ranged:
            self.send_header('Content-Range', f'bytes {start}-{end - 1}/{size}')
        self.end_headers()
        limit = end
        if kind == 'stall':  # this much, and then nothing, however often it's asked
            limit = min(end, size // 4)
        elif kind == 'drop' and self.path not in self.dropped:  # cut off once, half way
            self.dropped.add(self.path)
            limit = min(end, size // 2)
        try:
            for at in range(start, max(limit, start), 16384):
                self.wfile.write(data[at:min(at + 16384, limit)])
            self.wfile.flush()
            if kind == 'stall' and limit < end:
                time.sleep(60)
            if limit < end:
                self.close_connection = True
        except OSError:
            self.close_connection = True


def serve():
    server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), Handler)
    server.daemon_threads = True
    server.handle_error = lambda request, address: None  # a player that closes in mid-answer
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return f'http://127.0.0.1:{server.server_port}'


# The tests.

@test
def aspect():
    out = play('wide.ts', 'aspect', 'info', 'close')
    check('aspect 1024:576' in out or 'aspect 16:9' in out, 'anamorphic DVD video is 16:9')
    check(' 25/1 fps' in out, 'its frame rate')
    check('aspect 4:3' in play('narrow.ts', 'aspect', 'close'), 'and 4:3')
    check('aspect 20:11' in play('many.mkv', 'aspect', 'close'), 'square pixels')
    out = play('change.ts', 'aspect', 'play', 'wait=6000', 'aspect', 'close')
    check(re.findall(r'aspect (\S+)', out) == ['16:9', '4:3'], 'a change on the way')


@test
def tracks():
    out = play('many.mkv', 'tracks', 'close')
    check('audio tracks 3 playing 0\neng\t\tac3\t1\nfin\t\tac3\t0\nfin\tKommentit\tac3\t0\n' in out, 'audio tracks')
    check('subtitle tracks 4 playing -1\neng\t\tsubrip\t0\nfin\t\tass\t0\nfin\tVain vieraat\tsubrip\t2\n'
          'ger\t\thdmv_pgs_subtitle\t0\n' in out, 'subtitle tracks, all off')
    out = play('languages=fi,en', 'many.mkv', 'tracks', 'close')
    check('audio tracks 3 playing 1' in out, "the app's language, not its commentary")
    check('subtitle tracks 4 playing 2' in out, 'its forced subtitles on')
    out = play('languages=de,en', 'many.mkv', 'tracks', 'close')
    check('audio tracks 3 playing 0' in out and 'subtitle tracks 4 playing -1' in out, 'the second language')


@test
def audio_switch():
    out = play('many.mkv', 'play', 'wait=2000', 'tone', 'audio=1', 'wait=600', 'tone', 'pos', 'audio=2', 'wait=600', 'tone',
               'audio=0', 'wait=600', 'tone', 'pos', 'stats', 'close')
    check([round(t / 110) for t in tones(out)] == [4, 8, 16, 4], 'each track is heard', tones(out))
    at = [p[0] for p in numbers(r'pos (\d+)', out)]
    check(near(at[0], 2600, 250) and near(at[1] - at[0], 1200, 100), 'the clock runs on', at)
    silent = numbers(r'dropped (\d+) audio \d+ silent (\d+)', out)[0]
    check(silent[0] == 0 and silent[1] <= 2, 'no frame dropped, no gap', silent)
    out = play('many.mkv', 'play', 'wait=500', 'audio=1', 'audio=2', 'audio=1', 'seek=20000', 'wait=1000', 'tone', 'pos',
               'pause', 'audio=0', 'wait=300', 'play', 'wait=600', 'tone', 'close')
    check([round(t / 110) for t in tones(out)] == [8, 4], 'with a seek, and paused', tones(out))
    out = play('many.mkv', 'play', 'seek=27000', 'wait=1500', 'audio=1', 'end', 'audio=0', 'state', 'seek=5000', 'play',
               'wait=800', 'tone', 'close')
    check('end state 3' in out and 'state 3\n' in out.split('audio 0')[2] and near(tones(out)[0], 440, 10),
          'near the end, and after it')


@test
def spectrum():
    out = play('many.mkv', 'bands=32', 'play', 'wait=1000', 'bands=32', 'bands=64', 'audio=2', 'wait=1500', 'bands=32', 'volume=0',
               'wait=300', 'bands=32', 'tone', 'pause', 'wait=300', 'bands=32', 'play', 'wait=500', 'bands=32', 'close')
    got = numbers(r'bands (-?\d+) (-?\d+) highest (\d+) Hz at ([\d.]+), (\d+) over, level ([\d.]+)', out)
    check([g[0] for g in got] == [0, 1, 1, 1, 1, 0, 1], 'heard only while it plays', [g[0] for g in got])
    check([near(g[2], hz, hz * 0.12) for g, hz in zip(got[1:5], (440, 440, 1760, 1760))] == [True] * 4, 'the pitch', *[g[2] for g in got])
    check(all(g[4] <= 5 for g in got), 'the other bands are low', *[g[4] for g in got])
    # ffmpeg's sine is 1/8 of full scale, -18 dB: (70 - 18) / 60.
    check(near(got[1][3], 0.87, 0.04) and near(got[1][5], 0.088, 0.01), 'how loud', got[1])
    check(near(got[4][3], got[3][3], 0.02) and 'level 0.000' in re.findall('tone.*', out)[0], 'before the volume', got[4])
    print('       ', re.findall(r'\d+ us', out))


@test
def text_subtitles():
    out = play('many.mkv', 'subs=0', 'play', 'watch=7000', 'close')
    subs = re.findall(r'sub (\d+) (.*)', out)
    check([s[1] for s in subs] == ['', 'First line|and <i>second</i>', '', 'Another', ''], 'SubRip', subs)
    check(all(near(int(s[0]), t, 60) for s, t in zip(subs[1:], (1000, 3000, 4000, 6000))), 'on time')
    out = play('many.mkv', 'subs=1', 'play', 'watch=5500', 'close')
    subs = re.findall(r'sub (\d+) (.*)', out)
    first = '<i>Ylh\u00e4\u00e4ll\u00e4</i>, pilkku|toinen'
    check([s[1] for s in subs] == ['', first, first + '|P\u00e4\u00e4ll\u00e4', 'P\u00e4\u00e4ll\u00e4', ''],
          'ASS, its tags gone, two at once', subs)
    out = play('text.mp4', 'tracks', 'subs=0', 'play', 'watch=3500', 'close')
    check('mov_text' in out and 'First line|and <i>second</i>' in out, 'MP4 text')


@test
def subtitle_switch():
    out = play('many.mkv', 'play', 'wait=12000', 'subs=0', 'wait=300', 'sub', 'subs=1', 'wait=300', 'sub', 'subs=-1', 'sub',
               'seek=1500', 'subs=0', 'wait=400', 'sub', 'seek=10500', 'wait=500', 'sub', 'pause', 'seek=4500', 'wait=500',
               'sub', 'stats', 'close')
    subs = re.findall(r'sub (.*)', out)
    check(subs == ['A long one', 'Pitk\u00e4 rivi', '', 'First line|and <i>second</i>', 'A long one', 'Another'],
          'a track chosen shows what is on now, as after a seek and paused', subs)
    check(numbers(r'dropped (\d+)', out)[0][0] == 0, 'no frame dropped')


@test
def picture_subtitles():
    out = play('many.mkv', 'subs=3', 'play', 'watch=7000', 'picture=pgs.pam', 'close')
    subs = re.findall(r'sub (\d+) (.*)', out)
    check([s[1] for s in subs] == ['', '[600,900 700x80 on 1920x1080]', '', '[700,100 300x60 on 1920x1080]',
                                   '[800,900 320x64 on 1920x1080]'], 'Blu-ray', subs)
    with open(os.path.join(WORK, 'pgs.pam'), 'rb') as f:
        pixels = f.read().split(b'ENDHDR\n')[1]
    inside = tuple(pixels[(32 * 320 + 160) * 4:][:4])
    check(pixels[:4] == b'\0\0\0\xff' and inside[3] == 128 and all(near(c, 128, 3) for c in inside[:3]),
          'its colours, premultiplied', inside)
    out = play('dvd.mkv', 'subs=0', 'play', 'watch=5000', 'close')
    subs = re.findall(r'sub (\d+) (.*)', out)
    check(len(subs) >= 4 and 'on ' in subs[1][1] and subs[2][1] == '', 'DVD', subs)
    out = play('dvb.ts', 'tracks', 'subs=0', 'play', 'watch=5000', 'close')
    subs = re.findall(r'sub (\d+) (.*)', out)
    check(len(subs) >= 4 and 'on ' in subs[1][1] and subs[2][1] == '', 'DVB', subs)


@test
def side_files():
    out = play('languages=en', 'subtitles=latin.fi.srt', 'subtitles=utf16.sv.srt', 'subtitles=side.forced.en.vtt',
               'subtitles=zlib.fi.mks', 'subtitles=boxes.sup', 'subtitles=missing.srt', 'many.mkv', 'tracks', 'play',
               'wait=1300', 'sub', 'subs=4', 'wait=300', 'sub', 'subs=5', 'wait=300', 'sub', 'subs=7', 'wait=300', 'sub',
               'subs=8', 'wait=300', 'sub', 'seek=1200', 'wait=400', 'sub', 'close')
    check('subtitle tracks 9 playing 6' in out, 'listed after the file\'s own, the forced one on')
    check('fi\tlatin.fi.srt\tsubrip\t0\nsv\tutf16.sv.srt\tsubrip\t0\nen\tside.forced.en.vtt\twebvtt\t2\n'
          'fin\tzlib.fi.mks\tsubrip\t1\n\tboxes.sup\thdmv_pgs_subtitle\t0\n' in out, 'by their names')
    subs = re.findall(r'sub (.*)', out)
    check(subs[:4] == ['<i>Beside</i> & it', 'H\u00e4m\u00e4r\u00e4 \u201cy\u00f6\u201d', '\u00c5 \u4f60', 'Pakattu teksti'],
          'WebVTT, Windows-1252, UTF-16, zlib in Matroska', subs)
    check(subs[5].startswith('[600,900'), 'pictures, after a seek', subs[4:])


@test
def side_file_seek():
    # A text file's first line starts after 0, and the seek is to less than what's kept behind the clock: the file goes
    # back to its beginning, and the line that was read once shows again.
    out = play('subtitles=latin.fi.srt', 'many.mkv', 'subs=4', 'play', 'wait=1500', 'sub', 'seek=3000', 'wait=500', 'sub',
               'subs=-1', 'subs=4', 'wait=500', 'sub', 'close')
    subs = re.findall(r'sub (.*)', out)
    check(subs == ['H\u00e4m\u00e4r\u00e4 \u201cy\u00f6\u201d'] * 3, 'a text file\'s line after a seek, and with the track chosen again', subs)


@test
def behind_at_end():
    """H.264 at 1800 frames a second on one core, too fast to decode, to its end."""
    clip = os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../../samples/media/VideoApp/Assets/clip.mp4')
    ffmpeg('-stream_loop', '5', '-i', clip, '-an', '-c', 'copy', '-bsf:v', 'setts=ts=TS/60', 'fast.mp4')
    cores = os.sched_getaffinity(0)
    os.sched_setaffinity(0, {min(cores)})
    try:
        out = play('fast.mp4', 'play', 'end', 'close')
    finally:
        os.sched_setaffinity(0, cores)
    levels = re.findall(r'adk_media: video (?:behind|caught up), skipping (.*) at', play.log)
    check(levels and levels[-1] == 'the loop filter and every other non-reference frame', 'the end comes while behind',
          levels)
    check('end state 3' in out, 'and it ends')


@test
def cover_art():
    out = play('cover.flac', 'info', 'aspect', 'play', 'wait=800', 'tone', 'state', 'close')
    check('0x0, ' in out and 'aspect 0:1' in out and near(tones(out)[0], 440, 10), "an album's cover is no video")


@test
def protected():
    check('open -4477517 ' in play('protected.mp4', 'close'), 'MP4')
    check('open -4477517 ' in play('protected.wmv', 'close'), 'WMV')
    check('open player' in play('plain.wmv', 'close'), 'one that is not')


@test
def network():
    base = serve()
    out = play('user_agent=Kit Test/1', f'{base}/file/text.mp4', 'play', 'wait=1500', 'tone', 'seek=20000', 'wait=1000', 'pos',
               'close')
    check(near(tones(out)[0], 440, 10) and near(numbers(r'pos (\d+)', out)[0][0], 21000, 300), 'HTTP, with a seek')
    check('Kit Test/1' in Handler.agents, 'the user agent', Handler.agents)
    out = play('timeout_ms=1500', f'{base}/silent/text.mp4')
    took = numbers(r'open -\d+ in (\d+)', out)[0][0]
    check('open -110 ' in out and took < 1500 * 4 + 1000, 'a server that never answers', out.strip())
    out = play('cancel=700', f'{base}/silent/text.mp4')
    took = numbers(r'open -\d+ in (\d+)', out)[0][0]
    check(took < 1000 and 'cancelled in 0 ms' in out, 'an open cancelled', out.strip())
    out = play('cancel=0', f'{base}/silent/text.mp4')
    check(numbers(r'open -\d+ in (\d+)', out)[0][0] < 50, 'cancelled before it began', out.strip())
    out = play('timeout_ms=1500', f'{base}/drop/many.mkv', 'play', 'wait=1000', 'seek=24000', 'wait=3500', 'pos', 'tone', 'state',
               'close')
    check(near(tones(out)[0], 440, 10) and 'state 2' in out, 'a connection dropped is made again')
    out = play('timeout_ms=1500', f'{base}/stall/many.mkv', 'play', 'wait=1500', 'state', 'again=text.mp4', 'sound', 'wait=6000',
               'state', 'close')
    check(re.findall(r'state (\d)', out) == ['2', '4'], 'a server that stops fails in time')
    check(numbers(r'again -\d+ in (\d+)', out)[0][0] < 50 and numbers(r'sound in (\d+)', out)[0][0] < 50,
          'with nothing else held up')
    out = play('timeout_ms=20000', f'{base}/stall/many.mkv', 'play', 'wait=1500', 'close')
    check(numbers(r'close 0 in (\d+)', out)[0][0] < 400, 'closing while a read waits', out.strip().splitlines()[-1])
    out = play(f'subtitles={base}/file/latin.fi.srt', 'many.mkv', 'subs=4', 'play', 'wait=1500', 'sub', 'close')
    check('H\u00e4m\u00e4r\u00e4' in out, 'subtitles from a URL')


@test
def hls():
    base = serve()
    Handler.requests.clear()
    out = play('languages=fi', f'{base}/file/hls/all.m3u8', 'tracks', 'play', 'wait=2500', 'tone', 'audio=0', 'wait=5000', 'tone',
               'pos', 'seek=16000', 'wait=1500', 'tone', 'stats', 'close')
    check('audio tracks 2 playing 1' in out, 'renditions by language')
    check([round(t / 110) for t in tones(out)] == [8, 4, 4], 'each is heard', tones(out))
    asked = [r[1] for r in Handler.requests if 'english' in r[1] and r[1].endswith('.ts')]
    print('        segments of the first rendition fetched:', len(asked))

    out = play(f'{base}/file/hls/subs.m3u8', 'tracks', 'play', 'wait=2500', 'subs=0', 'wait=1200', 'sub', 'seek=18000',
               'wait=1200', 'sub', 'tone', 'close')
    check(re.findall(r'sub (.*)', out) == ['Alku', 'Loppu'] and 'fi\tSuomi\twebvtt\t0' in out, 'its subtitles')


if __name__ == '__main__':
    make_files()
    for t in tests:
        if not ONLY or t.__name__ in ONLY:
            print(t.__name__)
            try:
                t()
            except Exception as e:
                check(False, f'{t.__name__}: {type(e).__name__} {e}')
    print(f'{len(failures)} failed' if failures else 'all passed')
    sys.exit(bool(failures))
