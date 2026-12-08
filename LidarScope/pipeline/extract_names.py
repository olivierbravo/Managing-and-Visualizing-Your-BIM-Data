"""Toponymes pour l'appli : sommets, cols, falaises, villages, lacs.

Sources :
  * BD TOPO® (GeoPackage IGN, Etalab 2.0) : tables detail_orographique, zone_d_habitation,
    plan_d_eau, lieu_dit_non_habite… Les positions et les altitudes sont les meilleures.
  * OpenStreetMap (ODbL) : export JSON Overpass (requête générée par --overpass-query).
Les doublons (même nom normalisé à moins de 400 m) sont fusionnés en gardant la position
BD TOPO.

    python -m pipeline.extract_names --overpass-query 920000 6590000 930000 6600000 --margin 60000 > q.overpass
    curl -s --data-urlencode data@q.overpass https://overpass-api.de/api/interpreter > osm.json
    python -m pipeline.extract_names --osm osm.json --bdtopo BDTOPO_D039.gpkg --out names.tsv
"""
import argparse
import json
import math
import sqlite3
import struct
import sys
import unicodedata

try:
    from . import geo
except ImportError:
    import geo

HEADER = "kind\tname\tx\ty\tz\timportance\tsource\n"

# Correspondance BD TOPO → type de l'appli (attribut « nature »)
BDTOPO_TABLES = {
    "detail_orographique": {
        "Sommet": "Peak", "Pic": "Peak", "Col": "Pass", "Crête": "Ridge", "Escarpement": "Cliff",
        "Falaise": "Cliff", "Rochers": "Cliff",
    },
    "zone_d_habitation": {"Lieu-dit habité": "Hamlet", "Quartier": None, "Château": None, "Moulin": None},
    "plan_d_eau": {"Lac": "Lake", "Retenue": "Lake", "Retenue-barrage": "Lake", "Étang": "Lake", "Lagune": "Lake"},
    "lieu_dit_non_habite": {"Crête": "Ridge", "Montagne": "Peak", "Rochers": "Cliff"},
}


class Place:
    __slots__ = ("kind", "name", "x", "y", "z", "importance", "source")

    def __init__(self, kind, name, x, y, z=None, importance=0.3, source=""):
        self.kind, self.name, self.x, self.y, self.z = kind, name.strip(), x, y, z
        self.importance, self.source = importance, source

    def tsv(self):
        z = "" if self.z is None or (isinstance(self.z, float) and math.isnan(self.z)) else f"{self.z:.1f}"
        name = self.name.replace("\t", " ")
        return f"{self.kind}\t{name}\t{self.x:.1f}\t{self.y:.1f}\t{z}\t{self.importance:.3f}\t{self.source}\n"


def normalize(name):
    n = unicodedata.normalize("NFKD", name.lower())
    n = "".join(c for c in n if not unicodedata.combining(c))
    for art in ("le ", "la ", "les ", "l'", "mont ", "crêt ", "cret "):
        if n.startswith(art):
            n = n[len(art):]
    return "".join(c for c in n if c.isalnum())


# ----------------------------------------------------------------------------------- OSM
def overpass_query(xmin, ymin, xmax, ymax, margin=0):
    s, w, n, e = geo.l93_bbox_to_wgs84(xmin - margin, ymin - margin, xmax + margin, ymax + margin)
    bb = f"{s:.5f},{w:.5f},{n:.5f},{e:.5f}"
    return f"""[out:json][timeout:180];
(
  node["natural"~"^(peak|saddle|cliff)$"]["name"]({bb});
  node["place"~"^(town|village|hamlet|city)$"]["name"]({bb});
  way["natural"="water"]["name"]({bb});
  relation["natural"="water"]["name"]({bb});
);
out center tags;
"""


def from_osm(path):
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    out = []
    for el in data.get("elements", []):
        tags = el.get("tags", {})
        name = tags.get("name:fr") or tags.get("name")
        if not name:
            continue
        lat = el.get("lat", el.get("center", {}).get("lat"))
        lon = el.get("lon", el.get("center", {}).get("lon"))
        if lat is None:
            continue
        x, y = geo.wgs84_to_l93(lat, lon)
        nat, place = tags.get("natural"), tags.get("place")
        z = _float(tags.get("ele"))
        bonus = 0.15 if "wikidata" in tags else 0.0
        if nat == "peak":
            kind, imp = "Peak", min(1.0, (z or 500) / 2000) + bonus
        elif nat == "saddle":
            kind, imp = "Pass", 0.3 + bonus
        elif nat == "cliff":
            kind, imp = "Cliff", 0.3 + bonus
        elif nat == "water":
            kind, imp = "Lake", 0.4 + bonus
        elif place in ("town", "city"):
            kind, imp = "Town", 0.6 + _pop_bonus(tags)
        elif place == "village":
            kind, imp = "Village", 0.35 + _pop_bonus(tags)
        elif place == "hamlet":
            kind, imp = "Hamlet", 0.15
        else:
            continue
        out.append(Place(kind, name, x, y, z, min(imp, 1.0), "osm"))
    return out


def _pop_bonus(tags):
    p = _float(tags.get("population"))
    return 0.0 if not p else min(0.35, math.log10(max(p, 1)) / 15)


def _float(v):
    try:
        return float(str(v).replace(",", ".").split()[0])
    except (TypeError, ValueError, IndexError):
        return None


# ------------------------------------------------------------------------------ BD TOPO
def parse_gpkg_geometry(blob):
    """Géométrie GeoPackage → (x, y, z|None) représentatif : le point, le milieu d'une ligne,
    ou le centroïde du plus grand polygone."""
    if blob is None or bytes(blob[:2]) != b"GP":
        return None
    flags = blob[3]
    env = {0: 0, 1: 32, 2: 48, 3: 48, 4: 64}[(flags >> 1) & 7]
    rep, _, _ = _parse_wkb(memoryview(blob), 8 + env)
    return rep


def _parse_wkb(buf, off):
    """Renvoie (point représentatif, aire, position après la géométrie). WKB ISO et EWKB."""
    order = "<" if buf[off] == 1 else ">"
    gtype = struct.unpack_from(order + "I", buf, off + 1)[0]
    has_z = bool(gtype & 0x80000000)
    has_m = bool(gtype & 0x40000000)
    g = gtype & 0x0FFFFFFF
    base, iso = g % 1000, g // 1000
    has_z = has_z or iso in (1, 3)
    has_m = has_m or iso in (2, 3)
    dim = 2 + has_z + has_m
    o = off + 5
    fmt = order + "d" * dim

    def read_points(o):
        n = struct.unpack_from(order + "I", buf, o)[0]
        pts = [struct.unpack_from(fmt, buf, o + 4 + i * 8 * dim) for i in range(n)]
        return pts, o + 4 + n * 8 * dim

    def z_of(p):
        return p[2] if has_z else None

    if base == 1:
        p = struct.unpack_from(fmt, buf, o)
        return (p[0], p[1], z_of(p)), 0.0, o + 8 * dim
    if base == 2:
        pts, o = read_points(o)
        p = pts[len(pts) // 2]
        return (p[0], p[1], z_of(p)), 0.0, o
    if base == 3:
        nrings = struct.unpack_from(order + "I", buf, o)[0]
        o += 4
        rep, area = None, 0.0
        for r in range(nrings):
            pts, o = read_points(o)
            if r == 0 and pts:
                a = cx = cy = 0.0
                for p1, p2 in zip(pts, pts[1:]):
                    cr = p1[0] * p2[1] - p2[0] * p1[1]
                    a += cr
                    cx += (p1[0] + p2[0]) * cr
                    cy += (p1[1] + p2[1]) * cr
                if abs(a) < 1e-9:
                    rep = (sum(p[0] for p in pts) / len(pts), sum(p[1] for p in pts) / len(pts), None)
                else:
                    rep = (cx / (3 * a), cy / (3 * a), None)
                area = abs(a) / 2
        return rep, area, o
    if base in (4, 5, 6, 7):
        n = struct.unpack_from(order + "I", buf, o)[0]
        o += 4
        best, best_area = None, -1.0
        for _ in range(n):
            rep, area, o = _parse_wkb(buf, o)
            if area > best_area:
                best, best_area = rep, area
        return best, max(best_area, 0.0), o
    raise ValueError(f"type WKB non géré : {gtype}")


def from_bdtopo(gpkg_path, tables=BDTOPO_TABLES):
    con = sqlite3.connect(gpkg_path)
    out = []
    existing = {r[0].lower(): r[0] for r in con.execute("SELECT table_name FROM gpkg_contents")}
    for table, mapping in tables.items():
        real = existing.get(table)
        if not real:
            continue
        geom_col = con.execute("SELECT column_name FROM gpkg_geometry_columns WHERE table_name=?", (real,)).fetchone()[0]
        cols = {r[1].lower(): r[1] for r in con.execute(f'PRAGMA table_info("{real}")')}
        name_col = cols.get("toponyme") or cols.get("nom")
        nature_col = cols.get("nature")
        if not name_col:
            continue
        nature_sql = f'"{nature_col}"' if nature_col else "NULL"
        sel = (f'SELECT "{name_col}", {nature_sql}, "{geom_col}" FROM "{real}" '
               f'WHERE "{name_col}" IS NOT NULL AND "{name_col}" <> \'\'')
        for name, nature, blob in con.execute(sel):
            kind = mapping.get(nature) if mapping else "Other"
            if table == "zone_d_habitation" and nature not in mapping:
                kind = "Village"
            if not kind:
                continue
            g = parse_gpkg_geometry(blob)
            if not g:
                continue
            x, y, z = g
            imp = {"Peak": 0.6, "Lake": 0.5, "Village": 0.35, "Pass": 0.35, "Cliff": 0.35, "Ridge": 0.3, "Hamlet": 0.15}.get(kind, 0.2)
            if kind == "Peak" and z:
                imp = min(1.0, 0.3 + z / 2500)
            out.append(Place(kind, name, x, y, z if (z and z > -100) else None, imp, "bdtopo"))
    con.close()
    return out


# ---------------------------------------------------------------------------- fusion
def merge(primary, secondary, radius=400.0):
    """Ajoute les toponymes de `secondary` absents de `primary` (même nom normalisé à < radius m)."""
    grid = {}
    cell = radius

    def key(x, y):
        return int(x // cell), int(y // cell)

    result = list(primary)
    for p in primary:
        grid.setdefault(key(p.x, p.y), []).append(p)
    for s in secondary:
        kx, ky = key(s.x, s.y)
        ns = normalize(s.name)
        dup = None
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for p in grid.get((kx + dx, ky + dy), []):
                    if normalize(p.name) == ns and math.hypot(p.x - s.x, p.y - s.y) < radius:
                        dup = p
        if dup:
            dup.importance = max(dup.importance, s.importance)
            if dup.z is None:
                dup.z = s.z
        else:
            result.append(s)
            grid.setdefault((kx, ky), []).append(s)
    return result


def write_tsv(places, path):
    with open(path, "w", encoding="utf-8") as f:
        f.write(HEADER)
        for p in sorted(places, key=lambda p: (-p.importance, p.name)):
            f.write(p.tsv())


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--overpass-query", nargs=4, type=float, metavar=("XMIN", "YMIN", "XMAX", "YMAX"))
    ap.add_argument("--margin", type=float, default=0)
    ap.add_argument("--osm", help="réponse JSON d'Overpass")
    ap.add_argument("--bdtopo", nargs="*", default=[], help="GeoPackage(s) BD TOPO")
    ap.add_argument("--out", help="names.tsv")
    a = ap.parse_args(argv)
    if a.overpass_query:
        sys.stdout.write(overpass_query(*a.overpass_query, margin=a.margin))
        return
    places = []
    for g in a.bdtopo:
        places = merge(places, from_bdtopo(g))
    if a.osm:
        places = merge(places, from_osm(a.osm))
    write_tsv(places, a.out)
    print(f"{len(places)} toponymes → {a.out}")


if __name__ == "__main__":
    main()
