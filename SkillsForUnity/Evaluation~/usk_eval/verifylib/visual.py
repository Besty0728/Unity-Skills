"""Read and compare the PNG evidence produced by UnitySkills visual_capture."""
import struct
import zlib
from itertools import combinations
from pathlib import Path
from typing import NamedTuple

from ..scope import under

_SIGNATURE = b"\x89PNG\r\n\x1a\n"
_MAX_BYTES = 80 * 1024 * 1024
_MAX_DIMENSION = 4096
_CHANNELS = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}
_BOUNDS = bytes((0, 240, 217, 255))
_BOUNDS_STROKE = _BOUNDS * 2
_OVERLAYS = {_BOUNDS, bytes((15, 20, 26, 255)), b"\xff" * 4}
_HIGHLIGHT = (255, 40, 124, 255)


class CapturePng(NamedTuple):
    width: int
    height: int
    rgba: bytearray

    @property
    def size(self):
        return self.width, self.height


def png_pixels(ctx, path):
    """Decode a scoped PNG. Unity captures use non-interlaced 8-bit RGB or RGBA."""
    if not under(path, ctx.A):
        return None
    try:
        root = Path(ctx.project_path, ctx.A).resolve()
        image = Path(ctx.project_path, path).resolve()
        if not image.is_relative_to(root) or not image.is_file():
            return None
        with image.open("rb") as handle:
            data = handle.read(_MAX_BYTES + 1)
        if len(data) <= _MAX_BYTES:
            return _decode(data)
    except (OSError, RuntimeError, ValueError, zlib.error):
        return None
    return None


def _chunks(data):
    if not data.startswith(_SIGNATURE):
        raise ValueError("invalid PNG signature")
    data = memoryview(data)
    offset = len(_SIGNATURE)
    while offset + 12 <= len(data):
        size, kind = struct.unpack_from(">I4s", data, offset)
        start, stop = offset + 8, offset + 8 + size
        if stop + 4 > len(data) or zlib.crc32(data[offset + 4:stop]) != struct.unpack_from(">I", data, stop)[0]:
            raise ValueError("invalid PNG chunk")
        if kind == b"IEND" and (size or stop + 4 != len(data)):
            raise ValueError("invalid PNG end")
        yield kind, data[start:stop]
        offset = stop + 4
        if kind == b"IEND":
            return
    raise ValueError("invalid PNG end")


def _decode(data):
    chunks = _chunks(data)
    kind, header = next(chunks)
    if kind != b"IHDR" or len(header) != 13:
        raise ValueError("invalid PNG header")
    width, height, depth, color, compression, filters, interlace = struct.unpack(">2I5B", header)
    if (not 1 <= width <= _MAX_DIMENSION or not 1 <= height <= _MAX_DIMENSION
            or color not in _CHANNELS or depth != 8 or compression or filters or interlace):
        raise ValueError("unsupported PNG format")
    channels = _CHANNELS[color]
    stride = width * channels
    expected_size = (stride + 1) * height
    compressed, palette, transparency = [], b"", b""
    for kind, chunk in chunks:
        if kind == b"IDAT":
            compressed.append(chunk)
        elif kind == b"PLTE":
            palette = bytes(chunk)
        elif kind == b"tRNS":
            transparency = bytes(chunk)
        elif kind != b"IEND" and not kind[0] & 32:
            raise ValueError("unsupported critical PNG chunk")
    inflater = zlib.decompressobj()
    raw = inflater.decompress(b"".join(compressed), expected_size + 1)
    if len(raw) != expected_size or not inflater.eof or inflater.unused_data:
        raise ValueError("invalid PNG data")
    return CapturePng(width, height, _rgba(raw, width, height, stride, channels, color, palette, transparency))


def _unfilter(row, previous, mode, channels):
    if mode == 1:
        for x in range(channels, len(row)):
            row[x] = (row[x] + row[x - channels]) & 255
    elif mode == 2:
        for x, above in enumerate(previous):
            row[x] = (row[x] + above) & 255
    elif mode in (3, 4):
        for x, above in enumerate(previous):
            left = row[x - channels] if x >= channels else 0
            corner = previous[x - channels] if x >= channels else 0
            predictor = (left + above) // 2 if mode == 3 else _paeth(left, above, corner)
            row[x] = (row[x] + predictor) & 255
    elif mode != 0:
        raise ValueError("invalid PNG filter")


def _paeth(left, above, corner):
    a, b, c = abs(above - corner), abs(left - corner), abs(left + above - 2 * corner)
    if a <= b and a <= c:
        return left
    return above if b <= c else corner


def _rgba(raw, width, height, stride, channels, color, palette, transparency):
    if color == 3 and (not palette or len(palette) % 3 or len(palette) > 768 or len(transparency) > len(palette) // 3):
        raise ValueError("invalid PNG palette")
    if transparency and color in (4, 6):
        raise ValueError("unexpected PNG transparency")
    rgba = bytearray(width * height * 4)
    previous = bytes(stride)
    for y in range(height):
        offset = y * (stride + 1)
        row = bytearray(raw[offset + 1:offset + 1 + stride])
        _unfilter(row, previous, raw[offset], channels)
        previous = row
        start, end = y * width * 4, (y + 1) * width * 4
        rgba[start:end] = _rgba_row(row, width, color, palette, transparency)
    return rgba


def _rgba_row(row, width, color, palette, transparency):
    if color == 6:
        return row
    result = bytearray(b"\xff" * (width * 4))
    if color == 2 and not transparency:
        for channel in range(3):
            result[channel::4] = row[channel::3]
    elif color in (0, 4) and not transparency:
        gray = row[::2] if color == 4 else row
        for channel in range(3):
            result[channel::4] = gray
        if color == 4:
            result[3::4] = row[1::2]
    elif color == 3:
        for x, index in enumerate(row):
            offset = index * 3
            if offset + 3 > len(palette):
                raise ValueError("invalid PNG palette index")
            result[x * 4:x * 4 + 3] = palette[offset:offset + 3]
            if index < len(transparency):
                result[x * 4 + 3] = transparency[index]
    else:
        step = _CHANNELS[color]
        if color not in (0, 2) or len(transparency) != 2 * step:
            raise ValueError("invalid PNG transparency")
        transparent = struct.unpack(">" + "H" * step, transparency)
        for x in range(width):
            sample = row[x * step:(x + 1) * step]
            result[x * 4:x * 4 + 3] = sample * 3 if color == 0 else sample
            if tuple(sample) == transparent:
                result[x * 4 + 3] = 0
    return result


def _has_bounds(rows):
    # Native bounds draw horizontal and vertical cyan borders. Two adjacent pixels
    # distinguish an actual stroke from an accidental byte match in one pixel.
    for row in rows:
        start = row.find(_BOUNDS_STROKE)
        while start >= 0:
            if start % 4 == 0:
                return True
            start = row.find(_BOUNDS_STROKE, start + 1)
    return False


def has_bounds_marks(image):
    stride = image.width * 4
    return _has_bounds(image.rgba[start:start + stride] for start in range(0, len(image.rgba), stride))


def contact_sheet_evidence(image):
    """Count marked panels and check that each quadrant has distinct scene pixels."""
    if image.width % 2 or image.height % 2:
        return {"markedPanels": 0, "distinctViews": False}
    row_bytes = image.width * 4
    half_width, half_height = row_bytes // 2, image.height // 2
    panels = [
        [image.rgba[y * row_bytes + x:y * row_bytes + x + half_width] for y in range(start, start + half_height)]
        for start in (0, half_height)
        for x in (0, half_width)
    ]
    return {"markedPanels": sum(_has_bounds(rows) for rows in panels),
            "distinctViews": all(_distinct_views(a, b) for a, b in combinations(panels, 2))}


def _distinct_views(first, second):
    for a, b in zip(first, second):
        if a == b:
            continue
        for offset in range(0, len(a), 4):
            p, q = bytes(a[offset:offset + 4]), bytes(b[offset:offset + 4])
            if p != q and p not in _OVERLAYS and q not in _OVERLAYS:
                return True
    return False


def diff_evidence(before, after, diff):
    """Infer the interval of native visual diff thresholds consistent with these three PNGs."""
    if before.size != after.size or after.size != diff.size:
        return None
    low, high, highlighted = 0, 255, 0
    left, top, right, bottom = before.width, before.height, -1, -1
    rows = zip(struct.iter_unpack("4B", before.rgba), struct.iter_unpack("4B", after.rgba),
               struct.iter_unpack("4B", diff.rgba))
    for index, (a, b, result) in enumerate(rows):
        delta = max(abs(a[0] - b[0]), abs(a[1] - b[1]), abs(a[2] - b[2]), abs(a[3] - b[3]))
        if result == _HIGHLIGHT:
            highlighted += 1
            high = min(high, delta - 1)
            y, x = divmod(index, before.width)
            left, top, right, bottom = min(left, x), min(top, y), max(right, x), max(bottom, y)
        elif result == (b[0] // 3, b[1] // 3, b[2] // 3, 255):
            low = max(low, delta)
        else:
            return None
        if low > high:
            return None
    if not highlighted:
        return None
    return {"highlightedPixels": highlighted, "changedBounds": [left, top, right - left + 1, bottom - top + 1],
            "thresholdRange": [low, high]}


# Producer:Betsy
