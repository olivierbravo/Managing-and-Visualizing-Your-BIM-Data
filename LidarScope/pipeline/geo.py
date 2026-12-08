"""Lambert-93 (EPSG:2154) <-> WGS84, mêmes formules IGN que Core/Runtime/Geo/Lambert93.cs."""
import math

E = 0.0818191910428158
N = 0.7256077650532670
C = 11754255.426096
XS = 700000.0
YS = 12655612.049876
LON0 = math.radians(3.0)


def _latiso(phi):
    s = E * math.sin(phi)
    return math.log(math.tan(math.pi / 4 + phi / 2) * ((1 - s) / (1 + s)) ** (E / 2))


def wgs84_to_l93(lat, lon):
    phi, lam = math.radians(lat), math.radians(lon)
    r = C * math.exp(-N * _latiso(phi))
    g = N * (lam - LON0)
    return XS + r * math.sin(g), YS - r * math.cos(g)


def l93_to_wgs84(x, y):
    dx, dy = x - XS, y - YS
    r = math.hypot(dx, dy)
    gamma = math.atan2(dx, -dy)
    lam = LON0 + gamma / N
    l = -math.log(abs(r / C)) / N
    phi = 2 * math.atan(math.exp(l)) - math.pi / 2
    for _ in range(20):
        s = E * math.sin(phi)
        nxt = 2 * math.atan(((1 + s) / (1 - s)) ** (E / 2) * math.exp(l)) - math.pi / 2
        if abs(nxt - phi) < 1e-12:
            phi = nxt
            break
        phi = nxt
    return math.degrees(phi), math.degrees(lam)


def l93_bbox_to_wgs84(xmin, ymin, xmax, ymax):
    """Emprise WGS84 (sud, ouest, nord, est) englobant un rectangle Lambert-93."""
    pts = [l93_to_wgs84(x, y) for x in (xmin, xmax) for y in (ymin, ymax)]
    lats, lons = [p[0] for p in pts], [p[1] for p in pts]
    return min(lats), min(lons), max(lats), max(lons)
