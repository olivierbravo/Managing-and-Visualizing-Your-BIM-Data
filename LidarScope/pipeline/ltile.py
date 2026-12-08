"""Format de tuile LTIL (voir Core/Runtime/Terrain/TileFile.cs pour la spécification)."""
import struct
import zlib

import numpy as np

MAGIC = b"LTIL"
HEADER = struct.Struct("<4sHBBddfiiffi")  # 48 octets
assert HEADER.size == 48
INT16, UINT8 = 1, 2
NODATA_I16 = -32768
NODATA_U8 = 255


def write(path, values, origin_x, origin_y, cell, scale=0.1, offset=0.0, sample_type=INT16):
    """values : tableau 2D float (NaN = pas de donnée), ligne 0 = SUD."""
    values = np.asarray(values, dtype=np.float64)
    rows, cols = values.shape
    nan = np.isnan(values)
    q = np.round((np.where(nan, 0, values) - offset) / scale)
    if sample_type == INT16:
        q = np.clip(q, -32767, 32767).astype("<i2")
        q[nan] = NODATA_I16
        nodata = NODATA_I16
    elif sample_type == UINT8:
        q = np.clip(q, 0, 254).astype(np.uint8)
        q[nan] = NODATA_U8
        nodata = NODATA_U8
    else:
        raise ValueError(sample_type)
    comp = zlib.compressobj(9, zlib.DEFLATED, -15)  # Deflate brut, comme DeflateStream (.NET)
    payload = comp.compress(q.tobytes()) + comp.flush()
    with open(path, "wb") as f:
        f.write(HEADER.pack(MAGIC, 1, sample_type, 0, origin_x, origin_y, cell, cols, rows, scale, offset, nodata))
        f.write(payload)
    return 48 + len(payload)


def read(path):
    with open(path, "rb") as f:
        data = f.read()
    magic, ver, st, _, ox, oy, cell, cols, rows, scale, offset, nodata = HEADER.unpack_from(data)
    if magic != MAGIC or ver != 1:
        raise ValueError("tuile LTIL invalide")
    raw = zlib.decompress(data[48:], -15)
    dtype = "<i2" if st == INT16 else np.uint8
    q = np.frombuffer(raw, dtype=dtype).reshape(rows, cols)
    v = q.astype(np.float64) * scale + offset
    v[q == nodata] = np.nan
    return v, ox, oy, cell
