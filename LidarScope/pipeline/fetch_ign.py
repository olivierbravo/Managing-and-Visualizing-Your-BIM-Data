"""Fabrique une zone directement depuis les services en ligne de l'IGN (Géoplateforme),
sans rien télécharger à la main.

    python -m pipeline.fetch_ign --lieu "Montigny-sur-l'Ain" --out zones/
    python -m pipeline.fetch_ign --x 913150 --y 6627340 --out zones/

Sources (Licence Ouverte Etalab 2.0), toutes servies par data.geopf.fr :
  * WMS raster, format BIL 32 bits (altitudes en mètres, petit-boutiste) :
      - LiDAR HD MNS (sursol : arbres, bâtiments) au 1 m : horizon proche et calage ;
      - LiDAR HD MNT (sol nu) au 1 m : mode rayons X ;
      - RGE ALTI au 5 m et au 25 m : moyen et lointain ;
  * WFS BD TOPO V3 : sommets, crêtes, rochers, cols (detail_orographique), lieux habités
    (zone_d_habitation), lacs et étangs (plan_d_eau) ;
  * géocodage : pour --lieu.
Les téléchargements sont gardés dans --cache : relancer le script ne retélécharge rien.
"""
import argparse
import json
import math
import os
import time
import urllib.parse
import urllib.request

import numpy as np

try:
    from . import build_zone, extract_names, rasters
except ImportError:
    import build_zone, extract_names, rasters

GEOPF = "https://data.geopf.fr"
LAYER_MNS = "IGNF_LIDAR-HD_MNS_ELEVATION.ELEVATIONGRIDCOVERAGE.LAMB93"
LAYER_MNT = "IGNF_LIDAR-HD_MNT_ELEVATION.ELEVATIONGRIDCOVERAGE.LAMB93"
LAYER_RGE = "ELEVATION.ELEVATIONGRIDCOVERAGE.HIGHRES"
MAX_PX = 5000  # taille maximale d'une image WMS de la Géoplateforme (5010)
USER_AGENT = "LidarScope-pipeline/1.0"


def _get(url, tries=4, timeout=180):
    for k in range(tries):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
            with urllib.request.urlopen(req, timeout=timeout) as r:
                return r.read(), r.headers.get("Content-Type", "")
        except Exception:  # réseau capricieux : on réessaie avec une pause croissante
            if k == tries - 1:
                raise
            time.sleep(2 * (k + 1))


def geocode(lieu):
    q = urllib.parse.urlencode({"q": lieu, "limit": 1})
    data, _ = _get(f"{GEOPF}/geocodage/search?{q}")
    f = json.loads(data)["features"]
    if not f:
        raise SystemExit(f"Lieu introuvable : {lieu}")
    p = f[0]["properties"]
    return float(p["x"]), float(p["y"]), p["label"]


# ------------------------------------------------------------------------------- relief
def fetch_raster(layer, x0, y0, x1, y1, cell, folder, log=print):
    """Télécharge l'emprise en images WMS de MAX_PX au plus, écrites en .bil + .json
    (lisibles par rasters.read_any). Les dalles déjà présentes ne sont pas reprises."""
    os.makedirs(folder, exist_ok=True)
    span = MAX_PX * cell
    n = 0
    for cy in np.arange(y0, y1, span):
        for cx in np.arange(x0, x1, span):
            cx1, cy1 = min(cx + span, x1), min(cy + span, y1)
            cols, rows = int(round((cx1 - cx) / cell)), int(round((cy1 - cy) / cell))
            base = os.path.join(folder, f"{int(cx)}_{int(cy)}_{cell:g}m")
            if os.path.exists(base + ".json"):
                continue
            q = urllib.parse.urlencode({
                "SERVICE": "WMS", "VERSION": "1.3.0", "REQUEST": "GetMap", "LAYERS": layer, "STYLES": "",
                "CRS": "EPSG:2154", "BBOX": f"{cx},{cy},{cx1},{cy1}", "WIDTH": cols, "HEIGHT": rows,
                "FORMAT": "image/x-bil;bits=32"})
            data, ctype = _get(f"{GEOPF}/wms-r/wms?{q}")
            if "bil" not in ctype or len(data) != cols * rows * 4:
                raise RuntimeError(f"{layer} : réponse inattendue ({ctype}, {len(data)} octets) : {data[:200]!r}")
            with open(base + ".bil", "wb") as f:
                f.write(data)
            with open(base + ".json", "w") as f:
                json.dump({"origin_x": float(cx), "origin_y": float(cy), "cell": cell,
                           "cols": cols, "rows": rows, "order": "north_first", "dtype": "<f4"}, f)
            n += 1
    if n:
        log(f"  {layer} {cell:g} m : {n} image(s) téléchargée(s)")
    return folder


# --------------------------------------------------------------------------- toponymes
def _wfs(typename, bbox):
    feats, start = [], 0
    while True:
        q = urllib.parse.urlencode({
            "SERVICE": "WFS", "VERSION": "2.0.0", "REQUEST": "GetFeature", "TYPENAMES": typename,
            "OUTPUTFORMAT": "application/json", "SRSNAME": "EPSG:2154", "COUNT": 5000, "STARTINDEX": start,
            "BBOX": ",".join(str(int(v)) for v in bbox) + ",EPSG:2154"})
        data, _ = _get(f"{GEOPF}/wfs/ows?{q}")
        page = json.loads(data)["features"]
        feats += page
        if len(page) < 5000:
            return feats
        start += len(page)


def _anchor(geom):
    """Point représentatif : le point lui-même, ou le barycentre du plus grand polygone."""
    if not geom:
        return None
    t, c = geom["type"], geom["coordinates"]
    if t == "Point":
        return c[0], c[1], (c[2] if len(c) > 2 else None), 0.0
    if t == "MultiPoint":
        return c[0][0], c[0][1], (c[0][2] if len(c[0]) > 2 else None), 0.0
    polys = [c] if t == "Polygon" else c if t == "MultiPolygon" else None
    if polys is None:  # lignes : point du milieu
        pts = c if t == "LineString" else [p for line in c for p in line]
        p = pts[len(pts) // 2]
        return p[0], p[1], None, 0.0
    best = None
    for poly in polys:
        ring = np.asarray(poly[0], dtype=float)[:, :2]
        x, y = ring[:, 0], ring[:, 1]
        cross = x[:-1] * y[1:] - x[1:] * y[:-1]
        a = cross.sum() / 2
        if abs(a) < 1e-9:
            cx, cy = x.mean(), y.mean()
        else:
            cx = ((x[:-1] + x[1:]) * cross).sum() / (6 * a)
            cy = ((y[:-1] + y[1:]) * cross).sum() / (6 * a)
        if best is None or abs(a) > best[3]:
            best = (cx, cy, None, abs(a))
    return best


# importance BD TOPO : 1 (majeur) … 8 (mineur)
_IMP = {"1": 0.95, "2": 0.75, "3": 0.55, "4": 0.4, "5": 0.3, "6": 0.2, "7": 0.12, "8": 0.08}
_ORO = {"Sommet": "Peak", "Pic": "Peak", "Col": "Pass", "Crête": "Ridge", "Rochers": "Cliff",
        "Escarpement": "Cliff", "Falaise": "Cliff", "Cirque": "Cliff"}


def fetch_names(bbox, log=print):
    places = []
    for f in _wfs("BDTOPO_V3:detail_orographique", bbox):
        p = f["properties"]
        kind = _ORO.get(p.get("nature"))
        a = _anchor(f["geometry"])
        if kind and p.get("toponyme") and a:
            places.append(extract_names.Place(kind, p["toponyme"], a[0], a[1], a[2],
                                              _IMP.get(str(p.get("importance")), 0.2), "bdtopo"))
    for f in _wfs("BDTOPO_V3:zone_d_habitation", bbox):
        p = f["properties"]
        a = _anchor(f["geometry"])
        if p.get("nature") != "Lieu-dit habité" or not p.get("toponyme") or not a:
            continue
        imp = str(p.get("importance"))
        # importance 1 : chef-lieu de commune ; 2 : gros hameau ; au-delà : fermes et écarts,
        # trop nombreux pour un panorama
        if imp not in ("1", "2"):
            continue
        kind = "Village" if imp == "1" else "Hamlet"
        places.append(extract_names.Place(kind, p["toponyme"], a[0], a[1], None, {"1": 0.5, "2": 0.15}[imp], "bdtopo"))
    for f in _wfs("BDTOPO_V3:plan_d_eau", bbox):
        p = f["properties"]
        a = _anchor(f["geometry"])
        if not p.get("toponyme") or not a or a[3] < 20000:  # moins de 2 ha : mare, bassin
            continue
        area_bonus = min(0.4, max(0.0, math.log10(a[3]) - 4.3) / 4)  # un grand lac compte plus qu'un étang
        z = p.get("altitude_moyenne")
        places.append(extract_names.Place("Lake", p["toponyme"], a[0], a[1], float(z) if z else None,
                                          min(0.8, _IMP.get(str(p.get("importance")), 0.2) + area_bonus), "bdtopo"))
    # même nom à moins de 400 m (ex. lac découpé en plusieurs polygones) : un seul toponyme
    places = extract_names.merge([], places)
    log(f"  toponymes BD TOPO : {len(places)}")
    return places


def fill_altitudes(places, mosaics):
    """Les sommets de la BD TOPO n'ont pas toujours d'altitude : on la lit dans le MNT."""
    for p in places:
        if p.z is not None and p.z > -100:
            continue
        for m in mosaics:
            v = m.window(p.x - 2.5, p.y - 2.5, 5.0, 1, 1)[0, 0]
            if not np.isnan(v):
                p.z = float(v)
                break
    for p in places:
        if p.kind == "Peak" and p.z:
            p.importance = min(1.0, max(p.importance, 0.3 + p.z / 2500))


# ------------------------------------------------------------------------------- tout
def build(x, y, out, cache, lidar_radius=None, region_radius=50000, extra_points=(), log=print):
    """extra_points : autres points de vue (Lambert-93) qui doivent aussi avoir le 1 m."""
    x0, y0 = int(x // 10000 * 10000), int(y // 10000 * 10000)
    zone = build_zone.ZONE
    pad = 100  # marge pour le relief local (rayons X) en bord de zone
    log(f"Zone {build_zone.zone_id(x0, y0)} (Lambert-93 {x0}, {y0})")
    if lidar_radius:  # 1 m seulement autour des points de vue, pour un paquet plus léger
        pts = [(x, y)] + list(extra_points)
        lx0 = max(x0, min(px - lidar_radius for px, _ in pts) // 1000 * 1000)
        ly0 = max(y0, min(py - lidar_radius for _, py in pts) // 1000 * 1000)
        lx1 = min(x0 + zone, math.ceil(max(px + lidar_radius for px, _ in pts) / 1000) * 1000)
        ly1 = min(y0 + zone, math.ceil(max(py + lidar_radius for _, py in pts) / 1000) * 1000)
    else:
        lx0, ly0, lx1, ly1 = x0, y0, x0 + zone, y0 + zone
    mns = fetch_raster(LAYER_MNS, lx0, ly0, lx1, ly1, 1.0, os.path.join(cache, "mns_1m"), log)
    mnt = fetch_raster(LAYER_MNT, lx0 - pad, ly0 - pad, lx1 + pad, ly1 + pad, 1.0, os.path.join(cache, "mnt_1m"), log)
    m = 3000
    rge5 = fetch_raster(LAYER_RGE, x0 - m, y0 - m, x0 + zone + m, y0 + zone + m, 5.0, os.path.join(cache, "rge_5m"), log)
    cx, cy = x0 + zone / 2, y0 + zone / 2
    rge25 = fetch_raster(LAYER_RGE, cx - region_radius, cy - region_radius, cx + region_radius, cy + region_radius,
                         25.0, os.path.join(cache, "rge_25m"), log)

    names_path = os.path.join(cache, "names.tsv")
    if not os.path.exists(names_path):
        r = region_radius + 10000
        places = fetch_names((cx - r, cy - r, cx + r, cy + r), log)
        fill_altitudes(places, [rasters.Mosaic(rasters.list_rasters(rge5)), rasters.Mosaic(rasters.list_rasters(rge25))])
        extract_names.write_tsv(places, names_path)

    return build_zone.build(x0, y0, out, mnt_lidar=mnt, mns_lidar=mns, rge5=rge5, rge25=rge25,
                            names=names_path, region_radius=region_radius,
                            tile_bbox=(lx0, ly0, lx1, ly1), log=log)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--lieu", help="commune ou adresse (géocodage IGN)")
    ap.add_argument("--x", type=float, help="Lambert-93")
    ap.add_argument("--y", type=float)
    ap.add_argument("--out", required=True)
    ap.add_argument("--cache", default="data/ign_cache")
    ap.add_argument("--lidar-radius", type=float, help="ne garder le 1 m qu'à cette distance du point (m)")
    ap.add_argument("--vue", type=float, nargs=2, action="append", default=[], metavar=("X", "Y"),
                    help="autre point de vue (Lambert-93) à couvrir aussi au 1 m ; répétable")
    a = ap.parse_args(argv)
    if a.lieu:
        a.x, a.y, label = geocode(a.lieu)
        print(f"{label} : Lambert-93 {a.x:.0f} {a.y:.0f}")
    if a.x is None or a.y is None:
        ap.error("--lieu ou --x/--y")
    build(a.x, a.y, a.out, a.cache, a.lidar_radius, extra_points=[tuple(v) for v in a.vue])


if __name__ == "__main__":
    main()
