"""Reads and merges Mono AOT profiles (.aotprofile, the format in Mono's
profiler/aot.h), such as the ones Mono's AOT profiler records on the console
(docs/aot.md, "Compiled from a profile").

    python aotprofile.py stats A [B [N]]      methods in A; with B, how many B has that A hasn't (N of them listed)
    python aotprofile.py merge OUT A B [...]  writes OUT with every method of the profiles given

A merge keys records by name, not by their ids, so profiles recorded from
different builds of an app merge; the AOT compiler ignores the module ids.
"""
import struct, sys


def read(path):
    d = open(path, 'rb').read()
    assert d[:10] == b'AOTPROFILE'
    p = 14
    recs = {}
    order = []

    def i32():
        nonlocal p
        v = struct.unpack_from('<i', d, p)[0]; p += 4; return v

    def s():
        nonlocal p
        n = i32(); v = d[p:p + n].decode('utf-8'); p += n; return v
    while True:
        t = d[p]; p += 1
        if t == 0:
            break
        rid = i32()
        if t == 1:
            r = ('image', s(), s())
        elif t == 2:
            kind = d[p]; p += 1
            r = ('type', kind, i32(), i32(), s())
        elif t == 3:
            n = i32(); r = ('ginst', tuple(i32() for _ in range(n)))
        elif t == 4:
            r = ('method', i32(), i32(), i32(), s(), s())
        else:
            raise ValueError('record type %d at %d' % (t, p))
        recs[rid] = r
        order.append(rid)
    return recs, order


def keys(recs, order):
    """A key per record that doesn't depend on ids: images by name."""
    memo = {}

    def k(rid):
        if rid == -1:
            return None
        if rid in memo:
            return memo[rid]
        r = recs[rid]
        if r[0] == 'image':
            v = ('image', r[1])
        elif r[0] == 'type':
            v = ('type', r[1], k(r[2]), k(r[3]), r[4])
        elif r[0] == 'ginst':
            v = ('ginst', tuple(k(a) for a in r[1]))
        else:
            v = ('method', k(r[1]), k(r[2]), r[3], r[4], r[5])
        memo[rid] = v
        return v
    return [(rid, k(rid)) for rid in order]


def write(path, profiles):
    out = bytearray(b'AOTPROFILE' + struct.pack('<i', 0x00010000))
    ids = {}

    def emit(key, rec, remap):
        if key in ids:
            return ids[key]
        rid = len(ids) + 1
        ids[key] = rid
        enc = lambda v: v.encode('utf-8')
        ws = lambda v: struct.pack('<i', len(enc(v))) + enc(v)
        if rec[0] == 'image':
            out.extend(bytes([1]) + struct.pack('<i', rid) + ws(rec[1]) + ws(rec[2]))
        elif rec[0] == 'type':
            out.extend(bytes([2]) + struct.pack('<i', rid) + bytes([rec[1]]) + struct.pack('<ii', remap(rec[2]), remap(rec[3])) + ws(rec[4]))
        elif rec[0] == 'ginst':
            out.extend(bytes([3]) + struct.pack('<ii', rid, len(rec[1])) + b''.join(struct.pack('<i', remap(a)) for a in rec[1]))
        else:
            out.extend(bytes([4]) + struct.pack('<i', rid) + struct.pack('<iii', remap(rec[1]), remap(rec[2]), rec[3]) + ws(rec[4]) + ws(rec[5]))
        return rid
    for recs, order in profiles:
        local = {}
        remap = lambda r: -1 if r == -1 else local[r]
        for rid, key in keys(recs, order):
            local[rid] = emit(key, recs[rid], remap)
    out.extend(bytes(5))  # AOTPROF_RECORD_NONE and its id: the compiler reads both
    open(path, 'wb').write(bytes(out))
    return sum(1 for k in ids if k[0] == 'method')


def methods(recs, order):
    return {k for _, k in keys(recs, order) if k[0] == 'method'}


def name(k):
    t = k[1]
    return '%s:%s %s' % (t[4], k[4], k[5])


if __name__ == '__main__':
    if sys.argv[1] == 'stats':
        a = read(sys.argv[2]); ma = methods(*a)
        print(sys.argv[2], len(ma), 'methods')
        if len(sys.argv) > 3:
            b = read(sys.argv[3]); mb = methods(*b)
            print(sys.argv[3], len(mb), 'methods;', len(mb - ma), 'not in the first;', len(ma - mb), 'only in the first')
            for k in sorted(mb - ma, key=name)[:int(sys.argv[4]) if len(sys.argv) > 4 else 0]:
                print('  ', name(k))
    elif sys.argv[1] == 'merge':
        print(write(sys.argv[2], [read(p) for p in sys.argv[3:]]), 'methods in', sys.argv[2])
