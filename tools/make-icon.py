"""Draws the app icon (a keyhole on a teal tile) and writes it as a multi-size .ico. Standard library only."""
import struct, sys, zlib

def inside_tile(x, y, r=0.22):
    dx, dy = max(r - x, x - (1 - r), 0), max(r - y, y - (1 - r), 0)
    return dx * dx + dy * dy <= r * r

def inside_keyhole(x, y):
    if (x - .5) ** 2 + (y - .40) ** 2 <= .135 ** 2:
        return True
    return .42 <= y <= .74 and abs(x - .5) <= .055 + (y - .42) * .17

def png(n, ss=4):
    rows = bytearray()
    for py in range(n):
        rows.append(0)
        for px in range(n):
            r = g = b = a = 0
            for sy in range(ss):
                for sx in range(ss):
                    x, y = (px + (sx + .5) / ss) / n, (py + (sy + .5) / ss) / n
                    if inside_tile(x, y):
                        c = (255, 255, 255) if inside_keyhole(x, y) else (15 + int(10 * (1 - y)), 118 + int(40 * (1 - y)), 110 + int(36 * (1 - y)))
                        r += c[0]; g += c[1]; b += c[2]; a += 1
            rows += bytes((r // a, g // a, b // a, 255 * a // (ss * ss))) if a else bytes(4)
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", n, n, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(bytes(rows), 9)) + chunk(b"IEND", b"")

sizes = [16, 24, 32, 48, 64, 256]
images = [png(n) for n in sizes]
offset, out = 6 + 16 * len(sizes), struct.pack("<HHH", 0, 1, len(sizes))
for n, img in zip(sizes, images):
    out += struct.pack("<BBBBHHII", n % 256, n % 256, 0, 0, 1, 32, len(img), offset)
    offset += len(img)
open(sys.argv[1], "wb").write(out + b"".join(images))
