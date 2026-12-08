"""Pré-calcul serveur du mode rayons X : modèle de relief local (LRM) en 8 bits.

Même définition que ReliefVisualizer.LocalReliefModel (Core) : MNT moins sa moyenne glissante
(2 passes de moyenne carrée de rayon R), centré sur 128, ±range_m → ±127. Côté serveur, on calcule
sur une fenêtre élargie de 2 R, ce qui supprime l'effet de bord des dalles.
"""
import numpy as np


def box_mean(a, rad):
    """Moyenne carrée (2·rad+1)² en ignorant les NaN, par image intégrale."""
    valid = ~np.isnan(a)
    v = np.where(valid, a, 0.0)
    s = np.pad(v, ((1, 0), (1, 0))).cumsum(0).cumsum(1)
    n = np.pad(valid.astype(np.int64), ((1, 0), (1, 0))).cumsum(0).cumsum(1)
    rows, cols = a.shape
    r0 = np.clip(np.arange(rows) - rad, 0, rows)
    r1 = np.clip(np.arange(rows) + rad + 1, 0, rows)
    c0 = np.clip(np.arange(cols) - rad, 0, cols)
    c1 = np.clip(np.arange(cols) + rad + 1, 0, cols)
    S = s[r1][:, c1] - s[r0][:, c1] - s[r1][:, c0] + s[r0][:, c0]
    N = n[r1][:, c1] - n[r0][:, c1] - n[r1][:, c0] + n[r0][:, c0]
    with np.errstate(invalid="ignore", divide="ignore"):
        return np.where(N > 0, S / np.maximum(N, 1), np.nan)


def local_relief(mnt, cell, radius_m=12.0):
    """Écart au relief lissé, en mètres."""
    rad = max(1, int(round(radius_m / cell)))
    smooth = box_mean(box_mean(mnt, rad), rad)
    return mnt - smooth


def encode_lrm(lrm_m, range_m=1.0):
    """Mètres → valeurs 0..254 (128 = neutre). 255 est réservé à « pas de donnée »."""
    v = 128 + lrm_m / range_m * 127
    return np.clip(v, 0, 254)
