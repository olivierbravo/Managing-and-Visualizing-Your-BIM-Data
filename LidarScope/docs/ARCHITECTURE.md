# Architecture

## Flux de données

```
 SERVEUR (Python, une fois par zone)                     TÉLÉPHONE (Unity + Core C#)
 ───────────────────────────────────                     ───────────────────────────
 LiDAR HD MNS 50 cm ──► réduction 1 m ──► mns_1m/*.ltile ─┐
 LiDAR HD MNT 50 cm ──► relief local ───► xray_1m/*.ltile ┼─► ZoneRepository (téléchargement,
 RGE ALTI 5 m ───────────────────────► mnt_5m/zone.ltile  │   SHA-256, dalles 1 m en continu)
 RGE ALTI 25 m ──────────────────────► mnt_25m/region     │        │
 BD TOPO + OSM ──► extract_names ────► names.tsv ─────────┘        ▼
                                                           MultiResolutionTerrain
                                                                   │
              GNSS ──► Lambert-93 ──► LandscapeSession ──► HorizonComputer ──► HorizonProfile
                                         (tâche de fond)  LabelSolver ──────► étiquettes
                                                                   │
      Caméra AR ─► image 320×240 ─► ImageHorizonDetector ─► HorizonAligner ─┐
      Compas ───────────────────────────────────────────────────────────────┼─► HeadingFilter
      Suivi AR (lacet, tangage, roulis : gravité) ──────────────────────────┘        │
                                                                                    ▼
                                    geoRoot.rotation = −écart ──► LabelPresenter, TerrainMeshBuilder,
                                                                  XRayGroundOverlay
```

## Conventions de repères

| Repère | Axes | Remarques |
|---|---|---|
| Lambert-93 (EPSG:2154) | x = Est, y = Nord (m) | Toutes les données. Convergence des méridiens γ = 0,7256 × (λ − 3°) ; azimut grille = azimut vrai − γ (≈ −2,2° dans le Jura). |
| Grilles `HeightGrid` | ligne 0 = **sud**, colonne 0 = ouest | Valeur au centre de la cellule ; NaN = pas de donnée. |
| `geoRoot` (Unity) | x = Est, y = Haut, z = Nord | Origine : le sol sous l'observateur. Rotation Y = −écart de cap. |
| `CameraModel` | lacet = azimut grille, sens horaire ; tangage > 0 vers le haut ; roulis > 0 si le bord droit de l'image descend | Pixels : u vers la droite, v vers le bas. |
| Lacet AR (Unity) | `atan2(forward.x, forward.z)`, sens horaire vu du dessus | Unity est un repère main gauche, avec y en haut. |

## Format de tuile `.ltile`

En-tête de 48 octets en little-endian : `"LTIL"`, version, type (int16 / uint8), origine
sud-ouest (float64 × 2), pas, colonnes, lignes, échelle, décalage, valeur « pas de donnée ».
Il est suivi des échantillons compressés en **Deflate brut**, lisibles par `DeflateStream`
(.NET) et par `zlib` avec `wbits = -15`. Les altitudes sont stockées en décimètres (int16) et
le relief local en uint8 (128 = neutre). La spécification complète est dans
`Core/Runtime/Terrain/TileFile.cs`. Un test vérifie que C# relit bien une tuile écrite par
Python.

## Fils d'exécution

* L'horizon et les étiquettes sont calculés dans `Task.Run`. Chaque thread reçoit une
  copie de `MultiResolutionTerrain` (`CloneForThread`) : les grilles sont partagées en
  lecture, mais chaque copie a son propre cache.
* Le calage tourne aussi dans `Task.Run`, au plus deux fois par seconde, et jamais si le
  calcul précédent n'est pas fini.
* Le thread principal ne fait que lire les résultats et déplacer des Transform.
