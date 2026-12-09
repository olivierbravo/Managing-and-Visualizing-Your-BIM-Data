"""Fabrique un paquet hors ligne pour une zone de 10 × 10 km.

    python -m pipeline.build_zone --x 920000 --y 6590000 \
        --mnt-lidar data/lidarhd/mnt --mns-lidar data/lidarhd/mns \
        --rge5 data/rgealti5 --rge25 data/rgealti25 \
        --names data/names_jura.tsv --out zones/

Contenu du paquet zones/zone_0920_6590/ :
    mns_1m/E_N.ltile   100 dalles de 1 km : MNS LiDAR HD au 1 m (arbres et bâtiments compris),
                       pour l'horizon proche et le calage (la caméra voit la cime des arbres)
    xray_1m/E_N.ltile  100 dalles de 1 km : relief local du MNT (sol nu) en 8 bits, mode rayons X
    mnt_5m/zone.ltile  la zone et 3 km de marge au 5 m (RGE ALTI ou MNT LiDAR réduit)
    mnt_25m/region.ltile  ± 50 km au 25 m, pour l'horizon lointain
    names.tsv          toponymes dans un rayon de 60 km
    manifest.json      fichiers, tailles, empreintes SHA-256, sources et licences
"""
import argparse
import hashlib
import json
import os
import shutil
import time

import numpy as np

try:
    from . import ltile, rasters, xray
except ImportError:  # exécution directe : python build_zone.py
    import ltile, rasters, xray

ZONE = 10000
TILE = 1000


def zone_id(x0, y0):
    return f"zone_{int(x0 // 1000):04d}_{int(y0 // 1000):04d}"


def build(x0, y0, out_root, mnt_lidar=None, mns_lidar=None, rge5=None, rge25=None, names=None,
          region_radius=50000, mid_margin=3000, xray_radius=12.0, xray_range=1.0, tile_bbox=None, log=print):
    """tile_bbox : (xmin, ymin, xmax, ymax) pour ne produire les dalles 1 m que dans cette emprise."""
    if x0 % ZONE or y0 % ZONE:
        raise ValueError("Le coin sud-ouest de la zone doit être un multiple de 10 km")
    zid = zone_id(x0, y0)
    out = os.path.join(out_root, zid)
    os.makedirs(out, exist_ok=True)
    t0 = time.time()

    mnt = rasters.Mosaic(rasters.list_rasters(mnt_lidar)) if mnt_lidar else None
    mns = rasters.Mosaic(rasters.list_rasters(mns_lidar)) if mns_lidar else None
    m5 = rasters.Mosaic(rasters.list_rasters(rge5)) if rge5 else None
    m25 = rasters.Mosaic(rasters.list_rasters(rge25)) if rge25 else None
    surface = mns if mns and mns.items else mnt
    stats = {"tiles_1m": 0, "tiles_1m_empty": 0}

    # 1) Dalles de 1 km au 1 m
    pad = int(np.ceil(2 * xray_radius))  # marge pour un relief local sans effet de bord
    for d in ("mns_1m", "xray_1m", "mnt_5m", "mnt_25m"):
        os.makedirs(os.path.join(out, d), exist_ok=True)
    for ty in range(y0, y0 + ZONE, TILE):
        for tx in range(x0, x0 + ZONE, TILE):
            if tile_bbox and not (tile_bbox[0] <= tx < tile_bbox[2] and tile_bbox[1] <= ty < tile_bbox[3]):
                continue
            name = f"{tx // 1000:04d}_{ty // 1000:04d}.ltile"
            if surface and surface.items:
                s = surface.window(tx, ty, 1.0, TILE, TILE)
                if np.isnan(s).all():
                    stats["tiles_1m_empty"] += 1
                else:
                    ltile.write(os.path.join(out, "mns_1m", name), s, tx, ty, 1.0)
                    stats["tiles_1m"] += 1
            if mnt and mnt.items:
                g = mnt.window(tx - pad, ty - pad, 1.0, TILE + 2 * pad, TILE + 2 * pad)
                if not np.isnan(g).all():
                    lrm = xray.local_relief(g, 1.0, xray_radius)[pad:-pad, pad:-pad]
                    ltile.write(os.path.join(out, "xray_1m", name), xray.encode_lrm(lrm, xray_range),
                                tx, ty, 1.0, scale=1.0, offset=0.0, sample_type=ltile.UINT8)

    # 2) Niveau intermédiaire 5 m
    src5 = m5 if m5 and m5.items else mnt
    if src5 and src5.items:
        n = (ZONE + 2 * mid_margin) // 5
        g = src5.window(x0 - mid_margin, y0 - mid_margin, 5.0, n, n)
        ltile.write(os.path.join(out, "mnt_5m", "zone.ltile"), g, x0 - mid_margin, y0 - mid_margin, 5.0)

    # 3) Lointain 25 m
    src25 = m25 if m25 and m25.items else src5
    if src25 and src25.items:
        cx, cy = x0 + ZONE / 2, y0 + ZONE / 2
        n = int(2 * region_radius // 25)
        g = src25.window(cx - region_radius, cy - region_radius, 25.0, n, n)
        ltile.write(os.path.join(out, "mnt_25m", "region.ltile"), g, cx - region_radius, cy - region_radius, 25.0)

    # 4) Toponymes
    if names:
        cx, cy = x0 + ZONE / 2, y0 + ZONE / 2
        r2 = (region_radius + 10000) ** 2
        with open(names, encoding="utf-8") as fi, open(os.path.join(out, "names.tsv"), "w", encoding="utf-8") as fo:
            header = fi.readline()
            fo.write(header)
            for line in fi:
                f = line.rstrip("\n").split("\t")
                if len(f) >= 4 and (float(f[2]) - cx) ** 2 + (float(f[3]) - cy) ** 2 <= r2:
                    fo.write(line)

    manifest = write_manifest(out, zid, x0, y0, stats)
    log(f"{zid} : {stats['tiles_1m']} dalles 1 m, {manifest['total_bytes'] / 1e6:.1f} Mo, {time.time() - t0:.1f} s")
    return out, manifest


def write_manifest(out, zid, x0, y0, stats):
    files = []
    total = 0
    for root, _, fs in os.walk(out):
        for f in sorted(fs):
            if f == "manifest.json":
                continue
            p = os.path.join(root, f)
            with open(p, "rb") as fh:
                data = fh.read()
            rel = os.path.relpath(p, out).replace(os.sep, "/")
            files.append({"path": rel, "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()})
            total += len(data)
    manifest = {
        "id": zid,
        "format": 1,
        "crs": "EPSG:2154",
        "bbox": [x0, y0, x0 + ZONE, y0 + ZONE],
        "built": time.strftime("%Y-%m-%d"),
        "stats": stats,
        "total_bytes": total,
        "files": files,
        "attribution": [
            "Altimétrie : IGN – LiDAR HD, RGE ALTI® (Licence Ouverte Etalab 2.0)",
            "Toponymes : IGN – BD TOPO® (Licence Ouverte Etalab 2.0) ; © contributeurs OpenStreetMap (ODbL)",
        ],
    }
    with open(os.path.join(out, "manifest.json"), "w", encoding="utf-8") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=1)
    return manifest


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--x", type=int, required=True, help="coin sud-ouest de la zone, Lambert-93 (multiple de 10 km)")
    ap.add_argument("--y", type=int, required=True)
    ap.add_argument("--mnt-lidar", help="dossier des MNT LiDAR HD (.tif/.asc)")
    ap.add_argument("--mns-lidar", help="dossier des MNS LiDAR HD")
    ap.add_argument("--rge5", help="dossier RGE ALTI 5 m (.asc)")
    ap.add_argument("--rge25", help="dossier RGE ALTI 25 m (.asc)")
    ap.add_argument("--names", help="names.tsv produit par extract_names.py")
    ap.add_argument("--out", required=True)
    ap.add_argument("--zip", action="store_true", help="produit aussi zone_XXXX_YYYY.zip à télécharger")
    a = ap.parse_args(argv)
    out, _ = build(a.x, a.y, a.out, a.mnt_lidar, a.mns_lidar, a.rge5, a.rge25, a.names)
    if a.zip:
        shutil.make_archive(out, "zip", out)


if __name__ == "__main__":
    main()
