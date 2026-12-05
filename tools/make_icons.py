# 앱 아이콘 만들기 (외부 라이브러리 없음). 평면: 어두운 바탕 + 3x3 칸, 한 칸만 강조색.
import os
import struct
import zlib

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WEB = os.path.join(ROOT, 'web')
BG = (22, 22, 22)
TILE = (205, 205, 205)
ACCENT = (232, 146, 52)


def rrect(x, y, x0, y0, x1, y1, r):
    cx = min(max(x, x0 + r), x1 - r)
    cy = min(max(y, y0 + r), y1 - r)
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r


def render(size, rounded_bg):
    pad = size * 0.2
    gap = size * 0.06
    cell = (size - 2 * pad - 2 * gap) / 3
    rad = cell * 0.18
    bgr = size * 0.2
    ss = [(0.25, 0.25), (0.75, 0.25), (0.25, 0.75), (0.75, 0.75)]
    rows = []
    for py in range(size):
        row = bytearray([0])
        for px in range(size):
            acc = [0, 0, 0, 0]
            for ox, oy in ss:
                x, y = px + ox, py + oy
                if rounded_bg and not rrect(x, y, 0, 0, size, size, bgr):
                    continue
                col = BG
                gx, gy = (x - pad) / (cell + gap), (y - pad) / (cell + gap)
                if 0 <= gx < 3 and 0 <= gy < 3:
                    i, j = int(gx), int(gy)
                    x0, y0 = pad + i * (cell + gap), pad + j * (cell + gap)
                    if rrect(x, y, x0, y0, x0 + cell, y0 + cell, rad):
                        col = ACCENT if (i, j) == (2, 0) else TILE
                acc[0] += col[0]; acc[1] += col[1]; acc[2] += col[2]; acc[3] += 255
            row += bytes(a // 4 for a in acc)
        rows.append(bytes(row))

    def chunk(t, d):
        return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', size, size, 8, 6, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress(b''.join(rows), 9)) + chunk(b'IEND', b''))


if __name__ == '__main__':
    for s in (180, 192, 512):   # 폰 홈 화면용은 iOS가 알아서 둥글게 자르므로 꽉 찬 사각형
        with open(os.path.join(WEB, f'icon-{s}.png'), 'wb') as f:
            f.write(render(s, False))
    sizes = [16, 24, 32, 48, 256]
    pngs = [render(s, True) for s in sizes]
    head = struct.pack('<HHH', 0, 1, len(sizes))
    off = 6 + 16 * len(sizes)
    dirs = b''
    for s, p in zip(sizes, pngs):
        dirs += struct.pack('<BBBBHHII', s % 256, s % 256, 0, 0, 1, 32, len(p), off)
        off += len(p)
    with open(os.path.join(ROOT, 'src', 'MyDeck', 'app.ico'), 'wb') as f:
        f.write(head + dirs + b''.join(pngs))
    print('icons done')
