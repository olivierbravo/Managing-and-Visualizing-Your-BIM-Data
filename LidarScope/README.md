# LidarScope : le paysage nommé au mètre près, et le sol révélé sous la forêt

Appli Android / iOS de réalité augmentée qui s'appuie sur le **LiDAR HD de l'IGN**. On vise
le paysage, et l'appli :

* **nomme** les sommets, les crêtes, les falaises, les villages et les lacs, avec un relief
  à 1 m près de soi et non plus à 30 m ;
* passe en **mode « rayons X »** : le relief du sol nu (MNT) est plaqué au sol autour de soi.
  On y voit les chemins creux, les murets, les charbonnières, les dolines et les talus
  cachés par la forêt.

> Prototype de développement. Le moteur et le pipeline sont **testés**, avec 28 tests C# et
> 12 tests Python. Les scripts Unity sont écrits mais **pas encore essayés sur un téléphone**
> (voir « Limites connues »).

![Panorama calculé](docs/demo/panorama.svg)

| Ombrage classique | Relief local (LRM) | Rendu « rayons X » |
|---|---|---|
| ![](docs/demo/xray_hillshade_classique.png) | ![](docs/demo/xray_relief_local.png) | ![](docs/demo/xray_composite.png) |

*Rendus produits par la démo sur un relief de synthèse : trois charbonnières, un chemin creux
et un muret de 50 cm. L'ombrage classique les montre à peine ; le relief local les fait
ressortir.*

---

## Organisation

```
LidarScope/
├── Core/                      Moteur C# pur (aucune dépendance Unity), paquet Unity « file: »
│   └── Runtime/
│       ├── Geo/               Lambert-93 ⇄ WGS84 (formules IGN), courbure + réfraction
│       ├── Terrain/           Grilles, format de tuile .ltile, terrain multirésolution 1 / 5 / 25 m
│       ├── Horizon/           Calcul de l'horizon par lancer de rayons (3600 azimuts)
│       ├── Labels/            Visibilité des toponymes, priorités, anti-chevauchement
│       ├── Alignment/         Détection de l'horizon dans l'image, calage, filtre de cap
│       └── XRay/              Ombrage multidirectionnel, relief local (LRM), rendu composite
├── dotnet/                    Projets .NET pour compiler et tester Core hors Unity
│   ├── LidarScope.Tests/      Tests xUnit (relief de synthèse, aucun téléchargement)
│   └── LidarScope.Demo/       Démo en ligne de commande : panorama SVG et images rayons X
├── pipeline/                  Python : fabrication des paquets hors ligne
│   ├── build_zone.py          Zone de 10 × 10 km → dalles .ltile + manifeste
│   ├── extract_names.py       Toponymes BD TOPO (GeoPackage) + OSM (Overpass)
│   ├── rasters.py / ltile.py / xray.py / geo.py
│   └── tests/
├── Unity/                     Scripts AR Foundation (Android ARCore + iOS ARKit)
│   ├── Packages/manifest.json
│   └── Assets/LidarScope/{Scripts,Shaders}
└── docs/                      Architecture, plan de route, images de la démo
```

## Démarrage rapide

Il faut le SDK .NET 8 et Python 3.10 ou plus récent.

```bash
cd LidarScope

# Moteur : tests et démo
dotnet test dotnet/LidarScope.Tests
dotnet run --project dotnet/LidarScope.Demo -- demo-output   # panorama.svg + images rayons X

# Pipeline
pip install -r pipeline/requirements.txt
python -m pytest pipeline/tests
```

Sortie de la démo (relief de synthèse, observateur sur le point culminant) :

```
Horizon (3600 azimuts) calculé en 62 ms, œil à 2083.7 m
24/34 toponymes visibles (6 ms) :
  Pointe Sèche           az   75.5°  site -0.63°    8.8 km
  Crêt de la Neige       az  109.3°  site  0.28°   18.0 km
  …
Calage horizon (compas faux de +9°) : lacet -9.01° tangage +0.11° rms 0.055° inliers 99 % netteté 0.95 OK
```

## Avec de vraies données (Jura / Doubs)

### En une commande, directement depuis l'IGN

`pipeline/fetch_ign.py` interroge les services en ligne de la Géoplateforme (WMS BIL pour
le LiDAR HD et le RGE ALTI, WFS pour la BD TOPO) et fabrique le paquet de zone, sans aucun
téléchargement manuel ni rasterio :

```bash
python -m pipeline.fetch_ign --lieu "Montigny-sur-l'Ain" --lidar-radius 1500 \
    --vue 910280 6628240 --out zones --cache data/ign_cache
```

`--lidar-radius` limite le 1 m aux abords des points de vue (sinon 190 Mo pour 10 × 10 km).
La zone `zone_0910_6620` (Montigny-sur-l'Ain, 68 Mo) est livrée dans
`Unity/Assets/StreamingAssets/Zones/` : le projet Unity l'ouvre sans serveur. La position
simulée par défaut est une butte dégagée à 767 m, 3 km à l'ouest du village : aucun arbre ni
buisson plus haut que l'œil dans un rayon de 80 m, environ 700 toponymes visibles. Attention,
le MNS LiDAR montre chaque buisson : un arbuste de 4 m à 9 m de l'œil masque 16° de ciel. Depuis le village, en fond de vallée, arbres et maisons masquent
presque tout.

### À partir de fichiers téléchargés

1. **Télécharger** les dalles de la zone, en Lambert-93 :
   * LiDAR HD : MNT et MNS en dalles de 1 km (GeoTIFF) — <https://geoservices.ign.fr/lidarhd>
   * RGE ALTI® 5 m et 25 m (ASC) — <https://geoservices.ign.fr/rgealti>
   * BD TOPO® du département (GeoPackage) — <https://geoservices.ign.fr/bdtopo>

   Les adresses de téléchargement de l'IGN changent souvent (le service migre vers
   cartes.gouv.fr) : vérifier sur ces pages. Avant de choisir une zone, vérifier aussi que le
   LiDAR HD la couvre déjà.
2. **Toponymes** :
   ```bash
   python -m pipeline.extract_names --overpass-query 920000 6590000 930000 6600000 --margin 60000 > q.overpass
   curl -s --data-urlencode data@q.overpass https://overpass-api.de/api/interpreter > osm.json
   python -m pipeline.extract_names --bdtopo BDTOPO_D039.gpkg --osm osm.json --out names.tsv
   ```
3. **Paquet de zone** (`pip install rasterio` pour lire les GeoTIFF) :
   ```bash
   python -m pipeline.build_zone --x 920000 --y 6590000 \
       --mnt-lidar data/lidarhd/mnt --mns-lidar data/lidarhd/mns \
       --rge5 data/rgealti5 --rge25 data/rgealti25 --names names.tsv --out zones --zip
   ```
4. **Essayer sans téléphone** :
   `dotnet run --project dotnet/LidarScope.Demo -- out --zone zones/zone_0920_6590 --at 925400 6594800`

## Comment ça marche

### Étape 1 : horizon et noms

* Le **terrain multirésolution** combine trois niveaux : le MNS LiDAR à 1 m jusqu'à 1,5 km,
  le RGE ALTI à 5 m jusqu'à 12 km, puis le 25 m au-delà. Les dalles de 1 km au 1 m sont
  chargées en continu autour de soi.
* L'**horizon** est calculé par 3600 rayons (0,1°). Le pas grandit avec la distance, et la
  courbure terrestre et la réfraction (k = 0,13) sont prises en compte. Le calcul prend
  quelques dizaines de millisecondes sur un PC, en parallèle.
* Un toponyme est **visible** si aucun relief intermédiaire ne dépasse sa ligne de visée.
  Les villages sont visés 8 m au-dessus du sol, à hauteur des toits. Les étiquettes sont
  triées par importance (type, proéminence, population, distance), puis espacées en azimut.

### Étape 2 : AR et calage sur l'horizon

La boussole se trompe de 5 à 10°, et c'est surtout un **biais** : moyenner ne sert à rien.
Le suivi ARCore/ARKit est très stable, mais son cap de départ est arbitraire. On estime donc
**une seule grandeur**, l'écart entre le lacet AR et le nord de la grille :

1. le compas l'initialise ;
2. deux fois par seconde, l'image caméra est réduite à 320 × 240. On y cherche l'horizon par
   **programmation dynamique** : la courbe continue qui sépare le mieux le ciel, clair et
   bleu, du relief ;
3. `HorizonAligner` cherche le décalage de cap (± 15°, pas de 0,1° puis affinage) qui
   superpose l'horizon vu et l'horizon calculé. Il utilise un coût robuste (Huber) contre
   les arbres et les poteaux, puis itère avec reprojection ;
4. `HeadingFilter` (Kalman scalaire) fusionne le tout, puis tourne le repère géo de la scène.

Les tests et le prototypage ont fixé quelques règles :

| Règle | Pourquoi |
|---|---|
| **Le tangage vient de la gravité** (a priori σ = 0,5°) | Quand l'horizon est une pente régulière, une erreur de cap et une erreur de tangage donnent la même image : le calage serait ambigu. |
| **Pas de calage sur un horizon à moins de 300 m** | Avec une erreur GPS de 5 m, une crête à 60 m se décale de 5°. |
| **Horizon calculé sur le MNS** (arbres compris) pour le proche | La caméra voit la cime des arbres, pas le sol. Le MNT sert aux rayons X. |
| **Refus des horizons plats** (variation < 1° dans le champ) et des minimums peu nets | Mieux vaut ne rien corriger que corriger faux. Le résultat est marqué « douteux ». |
| **Compas ignoré sous 3° d'incertitude** | Son biais finirait par dominer le calage sur l'horizon. |

Sur les images de synthèse, le cap est retrouvé à **± 0,02°**, avec des sapins devant
l'horizon et une erreur de compas de 4 à 13°.

### Étape 3 : rayons X

On ne plaque pas l'ombrage brut : on plaque le **modèle de relief local** (LRM). C'est le MNT
moins sa version lissée sur 12 m. Le relief général disparaît, il ne reste que les
structures de 0,2 à 2 m. Le LRM est **pré-calculé sur le serveur** en 8 bits (1 octet/m²) :

* le calcul se fait sur une fenêtre élargie, donc sans effet de bord entre dalles ;
* le téléphone n'a rien à calculer, et le fichier se compresse bien.

Le shader colore les creux en bleu et les bosses en orange, laisse le sol neutre
transparent et ajoute un ombrage à la volée. L'overlay est drapé sur le MNT 5 m jusqu'à
200 m.

## Mise en place Unity

1. **Unity 6** (6.3 LTS ou plus récent) avec le module **Android Build Support**
   (OpenJDK, Android SDK & NDK), et **iOS Build Support** si l'on a un Mac.
2. Unity Hub → **Projects** → **Add** → **Add project from disk** → dossier `LidarScope/Unity`.
   Le `Packages/manifest.json` ne demande que uGUI, qui contient TextMeshPro, et le moteur
   (`fr.lidarscope.core` → `file:../../Core`). Le projet s'ouvre donc sans erreur, même sans
   les paquets AR.
3. Les scripts utilisent l'ancien système d'entrée (`Input`). S'il le faut, régler
   **Project Settings → Player → Active Input Handling** sur **Both**.
4. Scène **Panorama** (étape 1) : importer d'abord les ressources TextMeshPro
   (**Window → TextMeshPro → Import TMP Essential Resources**), puis lancer le menu
   **LidarScope → Créer la scène Panorama (étape 1)**. La scène est construite et câblée
   automatiquement. Sans zone téléchargée, **Lecture ▶** affiche le relief de synthèse
   « façon Jura » vu depuis son point culminant, avec les noms des sommets (mode démo,
   option `demoIfNoZone` de `LandscapeSession`). Souris : glisser pour tourner, molette pour zoomer.
5. Pour l'AR (étapes 2 et 3) : **Window → Package Manager → Unity Registry**, puis installer
   **AR Foundation**, **Google ARCore XR Plugin** et **Apple ARKit XR Plugin** dans la
   version proposée. Le symbole `LIDARSCOPE_AR` s'active alors tout seul et
   `ArHorizonCalibrator` est compilé. Ajouter ensuite `ARSession`, `XR Origin`,
   `ArHorizonCalibrator` et `XRayGroundOverlay` (shader `LidarScope/XRayGround`).
6. Lecteur Android : ARCore requis, IL2CPP, ARM64, permission de localisation.
   Lecteur iOS : `NSCameraUsageDescription` et `NSLocationWhenInUseUsageDescription`.

## Données, licences, stockage

* **IGN** (LiDAR HD, RGE ALTI, BD TOPO) : Licence Ouverte Etalab 2.0. Usage commercial
  autorisé, à condition de citer la source.
* **OpenStreetMap** : ODbL. La base de toponymes fusionnée est une base dérivée : il faut
  l'attribuer « © contributeurs OpenStreetMap » et la proposer sous ODbL. Pour l'éviter :
  BD TOPO seule.
* **Suisse** : swissALTI3D et swissNAMES3D (swisstopo) sont en données ouvertes. Il faudra
  ajouter la projection CH1903+/MN95.
* **Stockage** : un paquet de zone de 10 × 10 km se compose de 100 dalles MNS au 1 m, de
  100 dalles de relief local en 8 bits, de 5 m et de 25 m. On l'estime entre 100 et 200 Mo,
  à mesurer sur des données réelles. Le MNS au 2 m diviserait la plus grosse part par
  quatre, sans effet visible sur l'horizon au-delà de 300 m.

## Limites connues et suite

* **Scripts Unity non essayés sur appareil.** Ils compilent contre des bouchons des API
  Unity et AR Foundation, mais rien n'a tourné dans Unity ni sur téléphone. Le premier point
  à vérifier est le **sens de rotation de l'image capteur** en portrait
  (`SensorRollOffset`), qui varie entre ARCore et ARKit.
* Les tests du calage utilisent des **images de synthèse**. Il faut ensuite un jeu de
  photos réelles, prises depuis des belvédères du Jura avec des caps relevés au théodolite
  ou par visée de sommets. La brume, le contre-jour, les nuages bas et la neige
  demanderont sans doute un détecteur appris (segmentation du ciel), à brancher sur
  `IHorizonDetector`.
* Il reste à ajouter **le roulis** au calage. La gravité le donne déjà bien, mais un
  calage à 3 paramètres serait plus robuste.
* Il reste à mesurer **l'altitude de l'œil** : aujourd'hui sol + 1,6 m, alors que le GNSS
  vertical est médiocre et qu'au sommet d'une tour d'observation on est plus haut.

Plan détaillé : [docs/ROADMAP.md](docs/ROADMAP.md) · Architecture : [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
