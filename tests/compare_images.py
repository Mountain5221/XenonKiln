"""Compare two Xbox 360 program images, excluding selected build stamps.

Usage: python tests/compare_images.py work/linux.exe work/windows.exe
Use linker .exe files or program images already extracted from a XEX.
Exit status 0 means the layouts match and no differences were found outside
the excluded bytes. See docs/COMPARING.md for preparation and limitations.
"""
import struct, sys

def load(path):
    data = open(path, 'rb').read()
    pe = struct.unpack_from('<I', data, 60)[0]
    count, optional = struct.unpack_from('<H', data, pe + 6)[0], struct.unpack_from('<H', data, pe + 20)[0]
    table, sections = pe + 24 + optional, []
    for i in range(count):
        o = table + 40 * i
        size, va, raw_size, raw = struct.unpack_from('<IIII', data, o + 8)
        sections.append((data[o:o + 8].rstrip(b'\0').decode(), va, size, raw_size, raw))
    return data, pe, table + 40 * count, sections

def stamps(data):
    """Byte offsets that change on every build: link timestamps, checksum, and the debug-info ID."""
    data, pe, header_end, sections = data
    found = set(range(pe + 8, pe + 12)) | set(range(pe + 88, pe + 92))
    at = data.find(b'RSDS')
    while at >= 0:
        found |= set(range(at + 4, at + 24)); at = data.find(b'RSDS', at + 4)
    stamp = data[pe + 8:pe + 12]
    at = data.find(stamp)
    while at >= 0:
        found |= set(range(at, at + 4)); at = data.find(stamp, at + 1)
    return found

a, b = load(sys.argv[1]), load(sys.argv[2])
if len(a[0]) != len(b[0]) or a[3] != b[3]:
    print('DIFFERENT layout', len(a[0]), len(b[0])); print(a[3]); print(b[3]); sys.exit(1)
differ = [i for i in range(len(a[0])) if a[0][i] != b[0][i]]
allowed = stamps(a) | stamps(b)
real = [i for i in differ if i not in allowed]
print(f'{len(a[0])} bytes, {len(a[3])} sections: {len(differ)} bytes differ, {len(real)} outside build stamps')
for i in real[:10]: print(f'  at {i:#x}: {a[0][i]:02x} vs {b[0][i]:02x}')
sys.exit(1 if real else 0)
