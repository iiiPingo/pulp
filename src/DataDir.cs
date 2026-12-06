using System;
using System.Collections.Generic;
using System.IO;

namespace Pulp
{
    // Safe validation and copy-then-verify migration of Pulp's data directory (history.db, images/, thumbs/).
    // settings.ini and crash.log always stay in %APPDATA%\Pulp so Pulp knows where its data lives on startup.
    static class DataDir
    {
        public static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string full = Path.GetFullPath(path.Trim());
            string root = Path.GetPathRoot(full);
            if (!string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full;
        }

        public static bool PathsEqual(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            try { return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // Returns null when valid, or a plain human-readable error message when invalid.
        public static string ValidateTarget(string currentDir, string targetDir)
        {
            if (string.IsNullOrWhiteSpace(targetDir)) return "Choose a valid folder.";
            string cur, dst;
            try
            {
                cur = Normalize(currentDir);
                dst = Normalize(targetDir);
            }
            catch (Exception ex) { return "That folder path isn't valid: " + ex.Message; }

            if (string.Equals(cur, dst, StringComparison.OrdinalIgnoreCase))
                return "Pulp is already using that folder.";

            string curPrefix = cur.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? cur : cur + Path.DirectorySeparatorChar;
            if (dst.StartsWith(curPrefix, StringComparison.OrdinalIgnoreCase))
                return "Choose a folder outside the current Pulp data folder.";

            return null;
        }

        // Copy-then-verify migration with rollback on error so no data is ever lost.
        // Moves history.db (plus any remaining -wal/-shm), images/, and thumbs/ from fromDir to toDir.
        public static void Migrate(string fromDir, string toDir, Action<string, string> copyOverride = null)
        {
            string err = ValidateTarget(fromDir, toDir);
            if (err != null) throw new InvalidOperationException(err);

            string srcRoot = Normalize(fromDir);
            string dstRoot = Normalize(toDir);
            Directory.CreateDirectory(dstRoot);
            Directory.CreateDirectory(Path.Combine(dstRoot, "images"));
            Directory.CreateDirectory(Path.Combine(dstRoot, "thumbs"));

            var copies = new List<Tuple<string, string>>();
            foreach (var name in new[] { "history.db", "history.db-wal", "history.db-shm" })
            {
                string sf = Path.Combine(srcRoot, name);
                if (File.Exists(sf)) copies.Add(Tuple.Create(sf, Path.Combine(dstRoot, name)));
            }
            foreach (var sub in new[] { "images", "thumbs" })
            {
                string sdir = Path.Combine(srcRoot, sub);
                if (!Directory.Exists(sdir)) continue;
                string ddir = Path.Combine(dstRoot, sub);
                foreach (var sf in Directory.EnumerateFiles(sdir))
                    copies.Add(Tuple.Create(sf, Path.Combine(ddir, Path.GetFileName(sf))));
            }

            // Stage 1: copy all files to destination and verify byte length; roll back created destination files on error.
            var createdDst = new List<string>();
            try
            {
                foreach (var pair in copies)
                {
                    string sf = pair.Item1, df = pair.Item2;
                    bool existed = File.Exists(df);
                    if (copyOverride != null) copyOverride(sf, df);
                    else File.Copy(sf, df, true);
                    if (!existed) createdDst.Add(df);

                    long srcLen = new FileInfo(sf).Length;
                    long dstLen = new FileInfo(df).Length;
                    if (srcLen != dstLen)
                        throw new IOException("Copied file size mismatch for " + Path.GetFileName(sf));
                }
            }
            catch
            {
                foreach (var df in createdDst)
                    try { if (File.Exists(df)) File.Delete(df); } catch { }
                throw;
            }

            // Stage 2: destination verified; remove old copies from source folder.
            foreach (var pair in copies)
                try { if (File.Exists(pair.Item1)) File.Delete(pair.Item1); } catch { }
            foreach (var sub in new[] { "images", "thumbs" })
            {
                string sdir = Path.Combine(srcRoot, sub);
                try
                {
                    if (Directory.Exists(sdir) && Directory.GetFileSystemEntries(sdir).Length == 0)
                        Directory.Delete(sdir, false);
                }
                catch { }
            }
        }
    }
}
