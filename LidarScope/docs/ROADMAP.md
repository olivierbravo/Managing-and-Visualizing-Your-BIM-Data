# Plan de route

## MVP

| Étape | Contenu | État |
|---|---|---|
| 1. Prototype Jura / Doubs | Panorama 3D sans AR, noms des sommets | Moteur et pipeline faits et testés ; scène Unity à monter, puis essai sur une vraie zone (ex. `zone_0920_6590`, Saint-Claude) |
| 2. AR + calage horizon | Superposition sur la caméra, correction du cap | Algorithme fait et testé sur images de synthèse ; script AR Foundation écrit, **à essayer sur appareil** |
| 3. Rayons X | Relief local plaqué au sol, jusqu'à 200 m | Pré-calcul serveur + shader + overlay drapé écrits ; à régler sur le terrain (rayon 8 à 20 m, gain) |
| 4. France puis Suisse | Toutes les zones ; swissALTI3D | Pipeline par zone prêt ; ajouter MN95 (EPSG:2056) et un serveur de paquets |

## Prochaines actions conseillées

1. Fabriquer une zone réelle autour d'un belvédère connu (Crêt de la Neige, Mont d'Or,
   roche du Prêtre…) et comparer le panorama de la démo à une photo.
2. Monter la scène Panorama dans Unity et l'essayer sur un téléphone Android ARCore.
3. Constituer un **jeu de photos de référence** (20 à 50 belvédères, caps connus) : il
   mesurera le détecteur d'horizon dans des conditions réelles (brume, contre-jour, neige).
4. Mettre en place le stockage des paquets : un hébergement statique de fichiers suffit
   (CDN ou S3), le manifeste et les empreintes étant déjà produits.

## Idées pour la suite

* Détecteur d'horizon appris (segmentation du ciel, petit réseau ONNX via Unity Sentis),
  derrière l'interface `IHorizonDetector`.
* Calage à 3 paramètres (lacet, tangage, roulis) et altitude de l'œil estimée sur l'horizon.
* Rayons X : choix du rendu (LRM, ombrage multidirectionnel, ouverture du ciel), réglage du
  rayon, marquage de découvertes (charbonnières, tertres) à exporter vers le SRA. Attention à
  la réglementation sur la détection de métaux et les sites archéologiques.
* Offices de tourisme : mode « belvédère » avec panorama annoté imprimable.
