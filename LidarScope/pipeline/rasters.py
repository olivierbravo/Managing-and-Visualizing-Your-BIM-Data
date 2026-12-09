"""Lecture des MNT/MNS IGN et mosaïquage sur une grille cible alignée.

Formats :
  * .asc (ESRI ASCII Grid) : RGE ALTI 1 m / 5 m / 25 m, lu sans dépendance ;
  * .tif (GeoTIFF) : LiDAR HD (MNT / MNS à 50 cm), via rasterio s'il est installé ;
  * .bil + .json : images WMS de la Géoplateforme IGN (float32, nord en haut), voir fetch_ign.py.
Convention interne : tableau numpy, ligne 0 = SUD, origine = coin sud-ouest.
"""
import os
from dataclasses import dataclass

import numpy as np


@dataclass
class Raster:
    values: np.ndarray  # ligne 0 = sud
    origin_x: float
    origin_y: float
    cell: float

    @property
    def shape(self):
        return self.values.shape


def read_asc(path):
    header = {}
    with open(path, "r") as f:
        while True:
            pos = f.tell()
            line = f.readline()
            parts = line.split()
            if len(parts) == 2 and parts[0][0].isalpha():
                header[parts[0].lower()] = float(parts[1])
            else:
                f.seek(pos)
                break
        data = np.loadtxt(f, dtype=np.float64)
    ncols, nrows = int(header["ncols"]), int(header["nrows"])
    data = data.reshape(nrows, ncols)
    cell = header["cellsize"]
    if "xllcenter" in header:
        ox, oy = header["xllcenter"] - cell / 2, header["yllcenter"] - cell / 2
    else:
        ox, oy = header["xllcorner"], header["yllcorner"]
    nodata = header.get("nodata_value", -99999.0)
    data[data == nodata] = np.nan
    return Raster(np.flipud(data).copy(), ox, oy, cell)  # le fichier est écrit du nord au sud


def write_asc(path, r: Raster, nodata=-99999.0):
    v = np.flipud(np.where(np.isnan(r.values), nodata, r.values))
    rows, cols = v.shape
    with open(path, "w") as f:
        f.write(f"ncols {cols}\nnrows {rows}\nxllcorner {r.origin_x}\nyllcorner {r.origin_y}\n"
                f"cellsize {r.cell}\nNODATA_value {nodata}\n")
        np.savetxt(f, v, fmt="%.2f")


def read_geotiff(path):
    try:
        import rasterio
    except ImportError as e:
        raise RuntimeError("rasterio est nécessaire pour lire les GeoTIFF : pip install rasterio") from e
    with rasterio.open(path) as ds:
        v = ds.read(1).astype(np.float64)
        if ds.nodata is not None:
            v[v == ds.nodata] = np.nan
        t = ds.transform
        if t.b != 0 or t.d != 0:
            raise ValueError(f"{path} : raster tourné non géré")
        cell = t.a
        ox, oy = t.c, t.f + t.e * ds.height  # t.e < 0
        return Raster(np.flipud(v).copy(), ox, oy, cell)


def _bil_header(path):
    import json
    with open(os.path.splitext(path)[0] + ".json") as f:
        return json.load(f)


def read_bil(path):
    h = _bil_header(path)
    v = np.fromfile(path, dtype=h.get("dtype", "<f4")).astype(np.float64).reshape(h["rows"], h["cols"])
    v[(v < -1000) | (v > 9000)] = np.nan  # valeurs « pas de donnée » du service
    if h.get("order", "north_first") == "north_first":
        v = np.flipud(v)
    return Raster(v.copy(), h["origin_x"], h["origin_y"], h["cell"])


def read_any(path):
    ext = os.path.splitext(path)[1].lower()
    if ext == ".bil":
        return read_bil(path)
    if ext == ".asc":
        return read_asc(path)
    if ext in (".tif", ".tiff"):
        return read_geotiff(path)
    raise ValueError(f"format inconnu : {path}")


def list_rasters(folder):
    out = []
    for root, _, files in os.walk(folder):
        for f in sorted(files):
            if f.lower().endswith((".asc", ".tif", ".tiff", ".bil")):
                out.append(os.path.join(root, f))
    return out


def read_bounds(path):
    """(xmin, ymin, xmax, ymax, cell) sans charger les données."""
    ext = os.path.splitext(path)[1].lower()
    if ext == ".bil":
        h = _bil_header(path)
        return (h["origin_x"], h["origin_y"], h["origin_x"] + h["cols"] * h["cell"],
                h["origin_y"] + h["rows"] * h["cell"], h["cell"])
    if ext == ".asc":
        header = {}
        with open(path) as f:
            for _ in range(8):
                parts = f.readline().split()
                if len(parts) == 2 and parts[0][0].isalpha():
                    header[parts[0].lower()] = float(parts[1])
        cell = header["cellsize"]
        ox = header.get("xllcorner", header.get("xllcenter", 0) - cell / 2)
        oy = header.get("yllcorner", header.get("yllcenter", 0) - cell / 2)
        return ox, oy, ox + header["ncols"] * cell, oy + header["nrows"] * cell, cell
    import rasterio
    with rasterio.open(path) as ds:
        b = ds.bounds
        return b.left, b.bottom, b.right, b.top, ds.transform.a


class Mosaic:
    """Index des rasters source (emprises seulement) ; les données sont chargées à la demande,
    avec un petit cache : une zone LiDAR HD complète ne tient pas en mémoire."""

    def __init__(self, paths, cache_size=12):
        self.items = [(p,) + tuple(read_bounds(p)) for p in paths]
        self.cache_size = cache_size
        self._cache = {}
        self._order = []

    def bounds(self):
        if not self.items:
            return None
        return (min(i[1] for i in self.items), min(i[2] for i in self.items),
                max(i[3] for i in self.items), max(i[4] for i in self.items))

    def finest_cell(self):
        return min(i[5] for i in self.items)

    def _load(self, path):
        if path in self._cache:
            self._order.remove(path)
            self._order.append(path)
            return self._cache[path]
        r = read_any(path)
        self._cache[path] = r
        self._order.append(path)
        while len(self._order) > self.cache_size:
            del self._cache[self._order.pop(0)]
        return r

    def window(self, origin_x, origin_y, cell, cols, rows):
        """Rééchantillonne sur la grille demandée.
        Réduction par moyenne de blocs si le pas est un multiple entier du pas source et que les
        grilles sont alignées (cas des produits IGN) ; plus proche voisin sinon."""
        out = np.full((rows, cols), np.nan)
        xmax, ymax = origin_x + cols * cell, origin_y + rows * cell
        for path, sx0, sy0, sx1, sy1, scell in self.items:
            if sx1 <= origin_x or sx0 >= xmax or sy1 <= origin_y or sy0 >= ymax:
                continue
            r = self._load(path)
            factor = cell / r.cell
            k = int(round(factor))
            aligned = (abs(factor - k) < 1e-9 and k >= 1
                       and abs(((origin_x - r.origin_x) / r.cell) - round((origin_x - r.origin_x) / r.cell)) < 1e-6
                       and abs(((origin_y - r.origin_y) / r.cell) - round((origin_y - r.origin_y) / r.cell)) < 1e-6)
            if aligned:
                _paste_block_mean(out, r, origin_x, origin_y, cell, k)
            else:
                _paste_nearest(out, r, origin_x, origin_y, cell)
        return out


def _paste_block_mean(out, r, ox, oy, cell, k):
    rows, cols = out.shape
    # cellules cibles couvertes par la source
    c0 = max(0, int(np.ceil((r.origin_x - ox) / cell - 1e-9)))
    r0 = max(0, int(np.ceil((r.origin_y - oy) / cell - 1e-9)))
    srows, scols = r.shape
    c1 = min(cols, int(np.floor((r.origin_x + scols * r.cell - ox) / cell + 1e-9)))
    r1 = min(rows, int(np.floor((r.origin_y + srows * r.cell - oy) / cell + 1e-9)))
    if c1 <= c0 or r1 <= r0:
        return
    sc0 = int(round((ox + c0 * cell - r.origin_x) / r.cell))
    sr0 = int(round((oy + r0 * cell - r.origin_y) / r.cell))
    block = r.values[sr0:sr0 + (r1 - r0) * k, sc0:sc0 + (c1 - c0) * k]
    block = block.reshape(r1 - r0, k, c1 - c0, k)
    with np.errstate(invalid="ignore"), _quiet():
        mean = np.nanmean(block, axis=(1, 3))
    dst = out[r0:r1, c0:c1]
    m = ~np.isnan(mean)
    dst[m] = mean[m]


def _paste_nearest(out, r, ox, oy, cell):
    rows, cols = out.shape
    xs = ox + (np.arange(cols) + 0.5) * cell
    ys = oy + (np.arange(rows) + 0.5) * cell
    ci = np.floor((xs - r.origin_x) / r.cell).astype(int)
    ri = np.floor((ys - r.origin_y) / r.cell).astype(int)
    srows, scols = r.shape
    vc, vr = (ci >= 0) & (ci < scols), (ri >= 0) & (ri < srows)
    if not vc.any() or not vr.any():
        return
    sub = r.values[np.ix_(ri[vr], ci[vc])]
    dst = out[np.ix_(np.where(vr)[0], np.where(vc)[0])]
    m = ~np.isnan(sub)
    dst[m] = sub[m]
    out[np.ix_(np.where(vr)[0], np.where(vc)[0])] = dst


class _quiet:
    def __enter__(self):
        import warnings
        self._w = warnings.catch_warnings()
        self._w.__enter__()
        warnings.simplefilter("ignore", RuntimeWarning)

    def __exit__(self, *a):
        self._w.__exit__(*a)
