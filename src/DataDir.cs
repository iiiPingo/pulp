using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Pulp
{
    // Where Pulp keeps its files. Everything lives in one "Pulp Data" folder:
    //   Pulp Data\.pulp-data                    marker: this folder belongs to Pulp
    //   Pulp Data\History\pulp-history.db       text, links, file entries, pins (+ -wal / -shm)
    //   Pulp Data\Clipboard Images\             copied images, thumbnails in Thumbnails\
    //   Pulp Data\Config\                       pulp-settings.ini, pulp-crash.log, link-rules.txt
    // The only thing outside it is the pointer %APPDATA%\Pulp\location.ini (and its twin location.last).
    // Nothing here ever overwrites a history database. Callers close the database first (Store.FlushAndClose).
    static class DataDir
    {
        public const string RootName = "Pulp Data", MarkerName = ".pulp-data";

        public static string HistoryDir(string root) => Path.Combine(root, "History");
        public static string DbPath(string root) => Path.Combine(HistoryDir(root), "pulp-history.db");
        public static string ImagesDir(string root) => Path.Combine(root, "Clipboard Images");
        public static string ThumbsDir(string root) => Path.Combine(ImagesDir(root), "Thumbnails");
        public static string ConfigDir(string root) => Path.Combine(root, "Config");
        public static string SettingsPath(string root) => Path.Combine(ConfigDir(root), "pulp-settings.ini");
        public static string CrashPath(string root) => Path.Combine(ConfigDir(root), "pulp-crash.log");
        public static string RulesPath(string root) => Path.Combine(ConfigDir(root), "link-rules.txt");

        // %APPDATA%\Pulp. The tests point it at a temporary folder.
        public static string AppDirOverride { get; set; }
        public static string AppDir => AppDirOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulp");
        public static string DefaultRoot => Path.Combine(AppDir, RootName);
        public static string PointerPath => Path.Combine(AppDir, "location.ini");
        // a second copy of the pointer. Minibar's "Restore settings" puts back *.ini files, so if location.ini
        // changes behind Pulp's back this one shows it, and Pulp asks instead of switching silently.
        public static string LastPointerPath => Path.Combine(AppDir, "location.last");

        // the folder in use right now
        static string active;
        public static string Active { get => active ?? DefaultRoot; set => active = value; }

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

        // The "Pulp Data" folder for whatever was picked. Picking Pulp Data itself, something inside it,
        // or a folder that already holds one reuses it: never Pulp Data\Pulp Data.
        public static string ResolveRoot(string picked)
        {
            string full = Normalize(picked);
            for (var d = new DirectoryInfo(full); d != null; d = d.Parent)
                if (string.Equals(d.Name, RootName, StringComparison.OrdinalIgnoreCase)) return Normalize(d.FullName);
            return Path.Combine(full, RootName);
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

        public static void EnsureLayout(string root)
        {
            Directory.CreateDirectory(HistoryDir(root));
            Directory.CreateDirectory(ThumbsDir(root));
            Directory.CreateDirectory(ConfigDir(root));
            string marker = Path.Combine(root, MarkerName);
            if (!File.Exists(marker))
                File.WriteAllText(marker, "This folder belongs to Pulp (clipboard history). Don't sort, rename or delete what is inside.\r\n");
        }

        // ------------------------------------------------------------ what is already there
        public sealed class Found
        {
            public string DbPath;
            public string LegacyDir;   // set for the loose 1.6 layout (history.db, images\, thumbs\); null = new layout
        }

        // The 1.6 layout. Outside %APPDATA%\Pulp a file called history.db could be anyone's,
        // so Pulp's two picture folders must be next to it.
        public static bool HasLegacy(string dir) =>
            File.Exists(Path.Combine(dir, "history.db"))
            && (PathsEqual(dir, AppDir) || (Directory.Exists(Path.Combine(dir, "images")) && Directory.Exists(Path.Combine(dir, "thumbs"))));

        // a history database in the folder that was picked, in either layout
        public static Found FindExisting(string picked)
        {
            string root = ResolveRoot(picked);
            if (File.Exists(DbPath(root))) return new Found { DbPath = DbPath(root) };
            foreach (var dir in new[] { Normalize(picked), root, Path.GetDirectoryName(root) })
                if (!string.IsNullOrEmpty(dir) && HasLegacy(dir))
                    return new Found { DbPath = Path.Combine(dir, "history.db"), LegacyDir = dir };
            return null;
        }

        // ------------------------------------------------------------ Change folder
        public enum Choice { UseExisting, Replace, Cancel }

        // Everything Change folder does with files. The choice only matters when the picked folder
        // already has a history. Returns the folder to use from now on, or null for Cancel.
        public static string Switch(string currentRoot, string picked, Choice choice, Action<string, string> copyOverride = null)
        {
            string root = ResolveRoot(picked);
            string err = ValidateTarget(currentRoot, root);
            if (err != null) throw new InvalidOperationException(err);

            var found = FindExisting(picked);
            if (found == null) { Move(currentRoot, root, copyOverride); return root; }

            if (choice == Choice.UseExisting)
            {
                if (found.LegacyDir != null) MigrateLegacy(found.LegacyDir, root);
                EnsureLayout(root);
                return root;
            }
            if (choice == Choice.Replace)
            {
                var undo = BackUp(root, found);
                try { Move(currentRoot, root, copyOverride); }
                catch { undo(); throw; }
                return root;
            }
            return null;
        }

        // Renames the history that is about to be replaced to .bak (with its pictures). Returns how to undo it.
        static Action BackUp(string root, Found found)
        {
            EnsureLayout(root);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string bak = Free(Path.Combine(HistoryDir(root), "replaced-" + stamp + ".db"), ".bak");
            var done = new List<Tuple<string, string>>();
            Action undo = () =>
            {
                for (int i = done.Count - 1; i >= 0; i--)
                    try
                    {
                        if (Directory.Exists(done[i].Item2))
                        {
                            if (Directory.Exists(done[i].Item1)) DeleteEmpty(done[i].Item1 + Path.DirectorySeparatorChar + "Thumbnails", done[i].Item1);
                            Directory.Move(done[i].Item2, done[i].Item1);
                        }
                        else File.Move(done[i].Item2, done[i].Item1);
                    }
                    catch { }
            };
            try
            {
                File.Move(found.DbPath, bak);
                done.Add(Tuple.Create(found.DbPath, bak));
                if (File.Exists(found.DbPath + "-wal"))
                {
                    File.Move(found.DbPath + "-wal", bak + "-wal");
                    done.Add(Tuple.Create(found.DbPath + "-wal", bak + "-wal"));
                }
                try { File.Delete(found.DbPath + "-shm"); } catch { }
                // the old history keeps its own pictures, or the clean-up would later delete them
                if (found.LegacyDir == null && Directory.Exists(ImagesDir(root)))
                {
                    string imgBak = ImagesDir(root) + " (replaced " + stamp + ")";
                    Directory.Move(ImagesDir(root), imgBak);
                    done.Add(Tuple.Create(ImagesDir(root), imgBak));
                }
            }
            catch { undo(); throw; }
            return undo;
        }

        // a name that isn't taken: stem + ext, then stem-2 + ext...
        static string Free(string stem, string ext)
        {
            string p = stem + ext;
            for (int i = 2; File.Exists(p); i++) p = stem + "-" + i + ext;
            return p;
        }

        static readonly Regex PictureName = new Regex(@"^[0-9a-f]{40}\.png(\.tmp)?$", RegexOptions.IgnoreCase);

        // only files Pulp itself names: someone's own pictures in an "images" folder are never moved or deleted
        public static bool IsPulpPicture(string path) => PictureName.IsMatch(Path.GetFileName(path));

        static IEnumerable<string> Pictures(string dir) =>
            Directory.Exists(dir) ? Directory.EnumerateFiles(dir).Where(IsPulpPicture).ToList() : new List<string>();

        // Moves everything from one Pulp Data folder to another: copy, check, and only then remove the originals.
        // On any failure the copies are deleted and the originals are untouched.
        public static void Move(string fromRoot, string toRoot, Action<string, string> copyOverride = null)
        {
            string err = ValidateTarget(fromRoot, toRoot);
            if (err != null) throw new InvalidOperationException(err);
            if (File.Exists(DbPath(toRoot))) throw new InvalidOperationException("That folder already has a Pulp history.");
            EnsureLayout(toRoot);

            var files = new List<Tuple<string, string>>();
            foreach (var f in Pictures(ImagesDir(fromRoot))) files.Add(Tuple.Create(f, Path.Combine(ImagesDir(toRoot), Path.GetFileName(f))));
            foreach (var f in Pictures(ThumbsDir(fromRoot))) files.Add(Tuple.Create(f, Path.Combine(ThumbsDir(toRoot), Path.GetFileName(f))));
            foreach (var f in new[] { SettingsPath(fromRoot), RulesPath(fromRoot), CrashPath(fromRoot) })
                if (File.Exists(f)) files.Add(Tuple.Create(f, Path.Combine(ConfigDir(toRoot), Path.GetFileName(f))));
            string db = DbPath(fromRoot), newDb = DbPath(toRoot), partial = newDb + ".partial";
            if (File.Exists(db + "-wal")) files.Add(Tuple.Create(db + "-wal", newDb + "-wal"));
            if (File.Exists(db)) files.Add(Tuple.Create(db, partial));   // renamed last: a half copy is never mistaken for a history

            var created = new List<string>();
            var setAside = new List<Tuple<string, string>>();
            try
            {
                foreach (var pair in files)
                {
                    string from = pair.Item1, to = pair.Item2;
                    if (File.Exists(to))
                    {
                        // a picture with the same name is the same picture
                        if (IsPulpPicture(to) && new FileInfo(to).Length == new FileInfo(from).Length) continue;
                        string old = Free(to, ".bak");
                        File.Move(to, old);
                        setAside.Add(Tuple.Create(to, old));
                    }
                    created.Add(to);
                    if (copyOverride != null) copyOverride(from, to);
                    else File.Copy(from, to, false);
                    if (new FileInfo(from).Length != new FileInfo(to).Length)
                        throw new IOException("Copied file size mismatch for " + Path.GetFileName(from));
                }
                if (File.Exists(partial)) File.Move(partial, newDb);
            }
            catch
            {
                foreach (var f in created) try { File.Delete(f); } catch { }
                foreach (var p in setAside) try { File.Move(p.Item2, p.Item1); } catch { }
                throw;
            }

            // everything is safely at the new place
            foreach (var pair in files) try { File.Delete(pair.Item1); } catch { }
            try { File.Delete(db + "-shm"); } catch { }
            try { if (!File.Exists(db)) File.Delete(Path.Combine(fromRoot, MarkerName)); } catch { }
            DeleteEmpty(ThumbsDir(fromRoot), ImagesDir(fromRoot), HistoryDir(fromRoot), ConfigDir(fromRoot), fromRoot);
        }

        static void DeleteEmpty(params string[] dirs)
        {
            foreach (var d in dirs)
                try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d, false); }
                catch { }
        }

        // ------------------------------------------------------------ from the 1.6 layout
        // history.db + images\ + thumbs\ in legacyDir become History\ and Clipboard Images\ in root.
        // The old database file is kept as a .bak. Does nothing if root already has a history.
        public static bool MigrateLegacy(string legacyDir, string root, Action<string, string> moveOverride = null)
        {
            string oldDb = Path.Combine(legacyDir, "history.db");
            string newDb = DbPath(root), partial = newDb + ".partial";
            if (File.Exists(newDb) || !File.Exists(oldDb)) return false;
            EnsureLayout(root);

            var moved = new List<Tuple<string, string>>();
            try
            {
                foreach (var pair in new[] { Tuple.Create("images", ImagesDir(root)), Tuple.Create("thumbs", ThumbsDir(root)) })
                    foreach (var f in Pictures(Path.Combine(legacyDir, pair.Item1)))
                    {
                        string to = Path.Combine(pair.Item2, Path.GetFileName(f));
                        if (File.Exists(to)) continue;
                        if (moveOverride != null) moveOverride(f, to);
                        else File.Move(f, to);
                        moved.Add(Tuple.Create(f, to));
                    }
                if (File.Exists(oldDb + "-wal")) File.Copy(oldDb + "-wal", newDb + "-wal", true);   // the newest copies live here
                File.Copy(oldDb, partial, true);
                if (new FileInfo(oldDb).Length != new FileInfo(partial).Length) throw new IOException("Copied file size mismatch for history.db");
                File.Move(partial, newDb);
            }
            catch
            {
                try { File.Delete(partial); } catch { }
                try { File.Delete(newDb + "-wal"); } catch { }
                for (int i = moved.Count - 1; i >= 0; i--) try { File.Move(moved[i].Item2, moved[i].Item1); } catch { }
                throw;
            }

            try
            {
                string bak = Free(Path.Combine(HistoryDir(root), "before-1.7-history.db"), ".bak");
                File.Move(oldDb, bak);
                if (File.Exists(oldDb + "-wal")) File.Move(oldDb + "-wal", bak + "-wal");
                File.Delete(oldDb + "-shm");
            }
            catch { }   // leaving the old file where it was loses nothing
            DeleteEmpty(Path.Combine(legacyDir, "images"), Path.Combine(legacyDir, "thumbs"));
            return true;
        }

        // 1.6 kept settings.ini, crash.log and link-rules.txt loose in %APPDATA%\Pulp
        public static void MigrateLegacyConfig(string legacyDir, string root)
        {
            EnsureLayout(root);
            MoveConfig(Path.Combine(legacyDir, "settings.ini"), SettingsPath(root), Path.Combine(ConfigDir(root), "before-1.7-settings.bak"));
            MoveConfig(Path.Combine(legacyDir, "link-rules.txt"), RulesPath(root), Path.Combine(ConfigDir(root), "before-1.7-link-rules.bak"));
            MoveConfig(Path.Combine(legacyDir, "crash.log"), CrashPath(root), Path.Combine(ConfigDir(root), "before-1.7-crash.bak"));
        }

        static void MoveConfig(string from, string to, string keep)
        {
            if (!File.Exists(from) || File.Exists(to)) return;
            File.Copy(from, to, false);
            try { if (!File.Exists(keep)) File.Move(from, keep); }
            catch { }
        }

        // ------------------------------------------------------------ the pointer
        // null = no pointer file (or unreadable); "" = the default folder
        public static string ReadPointer(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
                {
                    var t = line.Trim();
                    if (t.StartsWith("folder=", StringComparison.OrdinalIgnoreCase)) return t.Substring(7).Trim();
                }
            }
            catch { }
            return null;
        }

        public static void SavePointer(string root)
        {
            Directory.CreateDirectory(AppDir);
            string text = "; Where Pulp keeps its data (change it in Settings > History). Empty = the Pulp Data folder next to this file.\r\n"
                        + "folder=" + (PathsEqual(root, DefaultRoot) ? "" : Normalize(root)) + "\r\n";
            File.WriteAllText(PointerPath, text, Encoding.UTF8);
            File.WriteAllText(LastPointerPath, text, Encoding.UTF8);
        }

        // datadir= from a 1.6 settings.ini
        static string LegacyDataDir(string settingsIni)
        {
            try
            {
                if (File.Exists(settingsIni))
                    foreach (var line in File.ReadAllLines(settingsIni, Encoding.UTF8))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0 && line.Substring(0, i).Trim().Equals("datadir", StringComparison.OrdinalIgnoreCase))
                            return line.Substring(i + 1).Trim();
                    }
            }
            catch { }
            return "";
        }

        public sealed class Plan
        {
            public string Root;        // the folder to use
            public string OtherRoot;   // location.ini now names a different folder than Pulp last used: ask before switching
            public string LegacyDir;   // 1.6 files to move into Root first
        }

        // what startup should do. Only reads files.
        public static Plan PlanStartup()
        {
            string ini = ReadPointer(PointerPath), last = ReadPointer(LastPointerPath);
            if (ini == null && last == null)
            {
                // first start with this layout: the 1.6 settings say where the history was
                string old = LegacyDataDir(Path.Combine(AppDir, "settings.ini"));
                if (old.Length == 0) return new Plan { Root = DefaultRoot, LegacyDir = AppDir };
                return new Plan { Root = ResolveRoot(old), LegacyDir = Normalize(old) };
            }
            Func<string, string> full = p => p.Length == 0 ? DefaultRoot : p;
            if (ini == null) return new Plan { Root = full(last) };   // pointer deleted: nothing is forgotten
            string wanted = full(ini);
            if (last != null && !PathsEqual(wanted, full(last)) && File.Exists(DbPath(full(last))))
                return new Plan { Root = full(last), OtherRoot = wanted };
            return new Plan { Root = wanted };
        }
    }
}
