using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace LidarScope.Terrain
{
    public enum TileSampleType : byte { Int16 = 1, UInt8 = 2 }

    /// <summary>
    /// Format de tuile « .ltile », écrit par le pipeline Python (pipeline/ltile.py).
    /// Tout est en little-endian :
    ///   0  char[4]  "LTIL"
    ///   4  uint16   version (1)
    ///   6  uint8    type d'échantillon (1 = int16, 2 = uint8)
    ///   7  uint8    réservé
    ///   8  float64  originX (Lambert-93, coin sud-ouest)
    ///  16  float64  originY
    ///  24  float32  taille de cellule (m)
    ///  28  int32    nombre de colonnes
    ///  32  int32    nombre de lignes
    ///  36  float32  échelle  (valeur = brut * échelle + décalage)
    ///  40  float32  décalage
    ///  44  int32    valeur « pas de donnée » (brute)
    ///  48  …        données compressées en Deflate brut, ligne 0 = sud
    /// </summary>
    public static class TileFile
    {
        public const int HeaderSize = 48;
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("LTIL");

        public static HeightGrid Read(string path)
        {
            using (var fs = File.OpenRead(path)) return Read(fs);
        }

        public static HeightGrid Read(Stream stream)
        {
            var br = new BinaryReader(stream, Encoding.ASCII, true);
            byte[] magic = br.ReadBytes(4);
            for (int i = 0; i < 4; i++)
                if (magic[i] != Magic[i]) throw new InvalidDataException("Ce n'est pas une tuile LTIL");
            ushort version = br.ReadUInt16();
            if (version != 1) throw new InvalidDataException("Version de tuile non gérée : " + version);
            var type = (TileSampleType)br.ReadByte();
            br.ReadByte();
            double ox = br.ReadDouble(), oy = br.ReadDouble();
            float cell = br.ReadSingle();
            int cols = br.ReadInt32(), rows = br.ReadInt32();
            float scale = br.ReadSingle(), offset = br.ReadSingle();
            int noData = br.ReadInt32();

            int n = cols * rows;
            int bytesPer = type == TileSampleType.Int16 ? 2 : 1;
            var raw = new byte[n * bytesPer];
            using (var ds = new DeflateStream(stream, CompressionMode.Decompress, true))
            {
                int read = 0;
                while (read < raw.Length)
                {
                    int r = ds.Read(raw, read, raw.Length - read);
                    if (r <= 0) throw new EndOfStreamException("Tuile tronquée");
                    read += r;
                }
            }

            var values = new float[n];
            if (type == TileSampleType.Int16)
            {
                for (int i = 0; i < n; i++)
                {
                    short s = (short)(raw[2 * i] | (raw[2 * i + 1] << 8));
                    values[i] = s == noData ? float.NaN : s * scale + offset;
                }
            }
            else
            {
                for (int i = 0; i < n; i++)
                    values[i] = raw[i] == noData ? float.NaN : raw[i] * scale + offset;
            }
            return new HeightGrid(ox, oy, cell, cols, rows, values);
        }

        /// <summary>Écriture (outils, tests). Les altitudes sont quantifiées en int16.</summary>
        public static void WriteInt16(Stream stream, HeightGrid g, float scale = 0.1f, float offset = 0f, short noData = short.MinValue)
        {
            var bw = new BinaryWriter(stream, Encoding.ASCII, true);
            bw.Write(Magic);
            bw.Write((ushort)1);
            bw.Write((byte)TileSampleType.Int16);
            bw.Write((byte)0);
            bw.Write(g.OriginX); bw.Write(g.OriginY);
            bw.Write((float)g.CellSize);
            bw.Write(g.Cols); bw.Write(g.Rows);
            bw.Write(scale); bw.Write(offset);
            bw.Write((int)noData);
            bw.Flush();
            var raw = new byte[g.Values.Length * 2];
            for (int i = 0; i < g.Values.Length; i++)
            {
                float v = g.Values[i];
                int q = float.IsNaN(v) ? noData : (int)Math.Round((v - offset) / scale);
                q = Math.Max(short.MinValue + 1, Math.Min(short.MaxValue, q));
                if (float.IsNaN(v)) q = noData;
                raw[2 * i] = (byte)(q & 0xFF);
                raw[2 * i + 1] = (byte)((q >> 8) & 0xFF);
            }
            using (var ds = new DeflateStream(stream, CompressionLevel.Optimal, true))
                ds.Write(raw, 0, raw.Length);
        }
    }
}
