using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace LidarScope.Labels
{
    public enum PlaceKind { Peak, Pass, Cliff, Ridge, Village, Town, Hamlet, Lake, Other }

    /// <summary>Toponyme en Lambert-93. Altitude NaN = à lire sur le terrain.</summary>
    public sealed class PlaceName
    {
        public PlaceKind Kind;
        public string Name;
        public double X, Y;
        public float Z = float.NaN;
        /// <summary>Importance de 0 à 1 (proéminence, population…) pour trier les étiquettes.</summary>
        public float Importance;
        public string Source; // "bdtopo", "osm"

        public override string ToString() { return Kind + " " + Name; }

        /// <summary>
        /// Lit le fichier « names.tsv » produit par pipeline/extract_names.py :
        /// kind  name  x  y  z  importance  source   (une ligne d'en-tête, z vide = inconnu)
        /// </summary>
        public static List<PlaceName> ReadTsv(TextReader reader)
        {
            var list = new List<PlaceName>();
            string line = reader.ReadLine(); // en-tête
            var inv = CultureInfo.InvariantCulture;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var f = line.Split('\t');
                if (f.Length < 6) continue;
                PlaceKind kind;
                if (!Enum.TryParse(f[0], true, out kind)) kind = PlaceKind.Other;
                list.Add(new PlaceName
                {
                    Kind = kind,
                    Name = f[1],
                    X = double.Parse(f[2], inv),
                    Y = double.Parse(f[3], inv),
                    Z = f[4].Length == 0 ? float.NaN : float.Parse(f[4], inv),
                    Importance = float.Parse(f[5], inv),
                    Source = f.Length > 6 ? f[6] : ""
                });
            }
            return list;
        }
    }
}
