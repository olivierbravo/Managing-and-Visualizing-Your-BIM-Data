import json
import math
import os
import sqlite3
import struct

import numpy as np
import pytest

from pipeline import build_zone, extract_names, geo, ltile, rasters, xray


def test_geo_matches_reference():
    # Valeurs pyproj (EPSG:4326 → 2154), identiques au test C#
    x, y = geo.wgs84_to_l93(46.5, 6.0)
    assert abs(x - 930013.9113782104) < 0.01 and abs(y - 6604369.954307859) < 0.01
    lat, lon = geo.l93_to_wgs84(x, y)
    assert abs(lat - 46.5) < 1e-9 and abs(lon - 6.0) < 1e-9


def test_geo_against_pyproj_grid():
    pyproj = pytest.importorskip("pyproj")
    t = pyproj.Transformer.from_crs(4326, 2154, always_xy=True)
    for lat in np.linspace(42.5, 51, 5):
        for lon in np.linspace(-4.5, 8, 5):
            ex, ey = t.transform(lon, lat)
            x, y = geo.wgs84_to_l93(lat, lon)
            assert abs(x - ex) < 0.01 and abs(y - ey) < 0.01


@pytest.mark.parametrize("stype", [ltile.INT16, ltile.UINT8])
def test_ltile_roundtrip(tmp_path, stype):
    rng = np.random.default_rng(0)
    if stype == ltile.INT16:
        v, scale = 500 + rng.random((30, 40)) * 900, 0.1
    else:
        v, scale = np.round(rng.random((30, 40)) * 250), 1.0
    v[3, 5] = np.nan
    p = tmp_path / "t.ltile"
    ltile.write(p, v, 920000, 6590000, 1.0, scale=scale, sample_type=stype)
    back, ox, oy, cell = ltile.read(p)
    assert (ox, oy, cell) == (920000, 6590000, 1.0)
    assert np.isnan(back[3, 5])
    m = ~np.isnan(v)
    assert np.max(np.abs(back[m] - v[m])) <= scale / 2 + 1e-9


def test_asc_roundtrip_and_orientation(tmp_path):
    v = np.arange(12, dtype=float).reshape(3, 4)  # ligne 0 = sud
    r = rasters.Raster(v, 1000, 2000, 5)
    p = tmp_path / "a.asc"
    rasters.write_asc(p, r)
    first_data_line = open(p).read().splitlines()[6]
    assert first_data_line.split()[0] == "8.00"  # le fichier commence par le nord
    back = rasters.read_asc(p)
    assert np.allclose(back.values, v) and back.origin_x == 1000 and back.cell == 5
    assert rasters.read_bounds(str(p)) == (1000, 2000, 1020, 2015, 5)


def test_mosaic_block_mean_and_nearest(tmp_path):
    v = np.arange(16, dtype=float).reshape(4, 4)
    rasters.write_asc(tmp_path / "s.asc", rasters.Raster(v, 0, 0, 0.5))
    m = rasters.Mosaic([str(tmp_path / "s.asc")])
    w = m.window(0, 0, 1.0, 2, 2)  # 0,5 m → 1 m : moyenne de blocs 2×2
    assert np.allclose(w, [[2.5, 4.5], [10.5, 12.5]])
    w = m.window(-0.25, 0, 1.0, 3, 2)  # non aligné → plus proche voisin, hors emprise = NaN
    assert w[0, 0] == 4 and w[0, 1] == 6 and np.isnan(w[0, 2])


def test_local_relief_detects_platform():
    g = np.fromfunction(lambda r, c: 600 + 0.2 * c + 0.1 * r, (120, 120))  # pente régulière
    yy, xx = np.mgrid[0:120, 0:120]
    g[(yy - 60) ** 2 + (xx - 60) ** 2 < 25] += 0.4  # petite bosse
    lrm = xray.local_relief(g, 1.0, 12)
    assert lrm[60, 60] > 0.25
    assert abs(lrm[60, 92]) < 0.05  # la pente seule est neutre (à plus de 2 R du bord)
    enc = xray.encode_lrm(lrm, 1.0)
    assert enc[60, 60] > 150 and 120 < enc[60, 92] < 136


def _synthetic_inputs(tmp_path, x0, y0):
    """2 dalles « LiDAR » au 1 m dans la zone (avec une charbonnière) + un RGE ALTI 25 m régional."""
    lidar = tmp_path / "mnt"
    lidar.mkdir()
    for tx in (x0, x0 + 1000):
        yy, xx = np.mgrid[0:1000, 0:1000]
        v = 700 + 0.05 * (xx + tx - x0) + 30 * np.sin(yy / 150.0)
        if tx == x0:
            v[(yy - 500) ** 2 + (xx - 500) ** 2 < 25] += 0.3
        rasters.write_asc(lidar / f"mnt_{tx}.asc", rasters.Raster(v, tx, y0, 1.0))
    reg = tmp_path / "rge25"
    reg.mkdir()
    n = 200
    yy, xx = np.mgrid[0:n, 0:n]
    v = 600 + 400 * np.exp(-((xx - 150) ** 2 + (yy - 150) ** 2) / 400.0)
    rasters.write_asc(reg / "rge25.asc", rasters.Raster(v, x0 - 45000, y0 - 45000, 25.0))
    return lidar, reg


def test_build_zone_end_to_end(tmp_path):
    x0, y0 = 920000, 6590000
    lidar, reg = _synthetic_inputs(tmp_path, x0, y0)
    names = tmp_path / "names.tsv"
    names.write_text(extract_names.HEADER
                     + "Peak\tCrêt Test\t923000.0\t6593000.0\t1000.0\t0.8\tbdtopo\n"
                     + "Peak\tTrès Loin\t1200000.0\t6593000.0\t\t0.8\tosm\n", encoding="utf-8")
    out, manifest = build_zone.build(x0, y0, str(tmp_path / "zones"), mnt_lidar=str(lidar), rge25=str(reg),
                                     names=str(names), region_radius=20000, log=lambda *_: None)
    assert os.path.basename(out) == "zone_0920_6590"
    assert manifest["stats"]["tiles_1m"] == 2  # pas de MNS : repli sur le MNT
    paths = {f["path"] for f in manifest["files"]}
    assert {"mns_1m/0920_6590.ltile", "xray_1m/0920_6590.ltile", "mnt_5m/zone.ltile",
            "mnt_25m/region.ltile", "names.tsv"} <= paths
    xr, ox, oy, cell = ltile.read(os.path.join(out, "xray_1m", "0920_6590.ltile"))
    assert xr.shape == (1000, 1000) and xr[500, 500] > 145
    m5, *_ = ltile.read(os.path.join(out, "mnt_5m", "zone.ltile"))
    assert m5.shape == (3200, 3200)
    assert not np.isnan(m5[600 + 10, 600 + 10])  # zone couverte par le LiDAR réduit au 5 m
    assert "Très Loin" not in open(os.path.join(out, "names.tsv"), encoding="utf-8").read()
    with open(os.path.join(out, "manifest.json"), encoding="utf-8") as f:
        assert "Etalab" in json.load(f)["attribution"][0]


def test_osm_parsing(tmp_path):
    data = {"elements": [
        {"type": "node", "lat": 46.38, "lon": 5.95, "tags": {"natural": "peak", "name": "Crêt Pela", "ele": "1495", "wikidata": "Q1"}},
        {"type": "node", "lat": 46.39, "lon": 5.86, "tags": {"place": "village", "name": "Les Bouchoux", "population": "250"}},
        {"type": "way", "center": {"lat": 46.47, "lon": 5.92}, "tags": {"natural": "water", "name": "Lac de l'Abbaye"}},
        {"type": "node", "lat": 46.4, "lon": 5.9, "tags": {"amenity": "bench"}},
    ]}
    p = tmp_path / "osm.json"
    p.write_text(json.dumps(data), encoding="utf-8")
    places = extract_names.from_osm(str(p))
    kinds = {pl.name: pl.kind for pl in places}
    assert kinds == {"Crêt Pela": "Peak", "Les Bouchoux": "Village", "Lac de l'Abbaye": "Lake"}
    pela = next(pl for pl in places if pl.name == "Crêt Pela")
    assert pela.z == 1495 and pela.importance > 0.8


def _gpkg_point_z(x, y, z):
    return b"GP\x00\x01" + struct.pack("<i", 2154) + struct.pack("<BIddd", 1, 1001, x, y, z)


def _gpkg_polygon(ring):
    wkb = struct.pack("<BII", 1, 3, 1) + struct.pack("<I", len(ring)) + b"".join(struct.pack("<dd", *p) for p in ring)
    env = struct.pack("<dddd", min(p[0] for p in ring), max(p[0] for p in ring), min(p[1] for p in ring), max(p[1] for p in ring))
    return b"GP\x00\x03" + struct.pack("<i", 2154) + env + wkb  # flags : enveloppe XY (32 octets)


def test_bdtopo_geopackage(tmp_path):
    p = tmp_path / "bdtopo.gpkg"
    con = sqlite3.connect(p)
    con.execute("CREATE TABLE gpkg_contents (table_name TEXT)")
    con.execute("CREATE TABLE gpkg_geometry_columns (table_name TEXT, column_name TEXT)")
    for t in ("detail_orographique", "plan_d_eau"):
        con.execute("INSERT INTO gpkg_contents VALUES (?)", (t,))
        con.execute("INSERT INTO gpkg_geometry_columns VALUES (?, 'geometrie')", (t,))
        con.execute(f"CREATE TABLE {t} (toponyme TEXT, nature TEXT, geometrie BLOB)")
    con.execute("INSERT INTO detail_orographique VALUES (?,?,?)", ("Crêt Pela", "Sommet", _gpkg_point_z(921000, 6592000, 1495.2)))
    con.execute("INSERT INTO detail_orographique VALUES (?,?,?)", ("Ignoré", "Grotte", _gpkg_point_z(1, 2, 3)))
    sq = [(920000, 6590000), (920200, 6590000), (920200, 6590100), (920000, 6590100), (920000, 6590000)]
    con.execute("INSERT INTO plan_d_eau VALUES (?,?,?)", ("Lac Carré", "Lac", _gpkg_polygon(sq)))
    con.commit()
    con.close()
    places = extract_names.from_bdtopo(str(p))
    by = {pl.name: pl for pl in places}
    assert set(by) == {"Crêt Pela", "Lac Carré"}
    assert by["Crêt Pela"].kind == "Peak" and abs(by["Crêt Pela"].z - 1495.2) < 1e-6
    assert abs(by["Lac Carré"].x - 920100) < 1e-6 and abs(by["Lac Carré"].y - 6590050) < 1e-6


def test_merge_deduplicates():
    a = [extract_names.Place("Peak", "Crêt de la Neige", 1000, 1000, 1720, 0.6, "bdtopo")]
    b = [extract_names.Place("Peak", "Crêt de la neige", 1100, 1050, None, 0.9, "osm"),
         extract_names.Place("Peak", "Autre", 1000, 1000, None, 0.5, "osm")]
    m = extract_names.merge(a, b)
    assert len(m) == 2
    assert m[0].source == "bdtopo" and m[0].importance == 0.9


def test_overpass_query_bbox():
    q = extract_names.overpass_query(920000, 6590000, 930000, 6600000)
    assert "natural" in q and "out center" in q
    s, w, n, e = geo.l93_bbox_to_wgs84(920000, 6590000, 930000, 6600000)
    assert 46.2 < s < n < 46.6 and 5.7 < w < e < 6.1


def test_bil_wms_lu_nord_en_haut(tmp_path):
    """Image BIL de la Géoplateforme : float32 petit-boutiste, première ligne = nord."""
    import json
    from pipeline import rasters
    v = np.array([[3, 4], [1, 2]], dtype="<f4")  # nord : 3 4 ; sud : 1 2
    v[0, 1] = -99999  # pas de donnée
    v.tofile(tmp_path / "a.bil")
    (tmp_path / "a.json").write_text(json.dumps({"origin_x": 100.0, "origin_y": 200.0, "cell": 1.0,
                                                 "cols": 2, "rows": 2, "order": "north_first", "dtype": "<f4"}))
    r = rasters.read_any(str(tmp_path / "a.bil"))
    assert r.values[0].tolist() == [1, 2] and r.values[1, 0] == 3 and np.isnan(r.values[1, 1])
    assert rasters.read_bounds(str(tmp_path / "a.bil")) == (100.0, 200.0, 102.0, 202.0, 1.0)
    w = rasters.Mosaic([str(tmp_path / "a.bil")]).window(100, 200, 1.0, 2, 2)
    assert w[0, 0] == 1 and w[1, 0] == 3


def test_point_representatif_d_un_lac():
    from pipeline.fetch_ign import _anchor
    carre = {"type": "MultiPolygon", "coordinates": [
        [[[0, 0], [10, 0], [10, 10], [0, 10], [0, 0]]],
        [[[100, 100], [101, 100], [101, 101], [100, 101], [100, 100]]]]}
    x, y, z, aire = _anchor(carre)
    assert abs(x - 5) < 1e-9 and abs(y - 5) < 1e-9 and z is None and abs(aire - 100) < 1e-9
    assert _anchor({"type": "Point", "coordinates": [1, 2, 3]})[:3] == (1, 2, 3)
