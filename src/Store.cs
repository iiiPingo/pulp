using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Pulp
{
    enum Kind { Text = 0, Link = 1, Files = 2, Image = 3 }

    // one row as the panel needs it (light: no rich formats, preview only)
    class Item
    {
        public long Id;
        public Kind Kind;
        public long Ts;            // last copied, unix ms
        public bool Pinned;
        public string Preview;     // first ~400 chars (text / url / paths / ocr)
        public string App;
        public string Img;         // image file name (hash.png)
        public int W, H, Lines, Len;
        public long Bytes;
        public string Original;    // link before cleaning (stage 2)
        public bool HasOcr;
        public bool IsHidden;      // masked in the list until explicitly revealed
    }

    // everything needed to put an item back on the clipboard
    class Full
    {
        public long Id;
        public Kind Kind;
        public string Text;
        public byte[] Html, Rtf;
        public string Img;
        public string Original;
    }

    class Store : IDisposable
    {
        public readonly string Dir, ImgDir, ThumbDir;
        readonly SqliteDb db;

        public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // bump when the tables change: a history last written by another version is checked once on opening
        const string SchemaVersion = "3";

        // true when opening found the history damaged and repaired it in place (REINDEX)
        public bool Repaired { get; private set; }

        // dir is a "Pulp Data" folder (DataDir.cs).
        // verify: check the file end to end even if it was closed cleanly (after a move, a restore or a migration).
        public Store(string dir, bool verify = false)
        {
            Dir = dir;
            DataDir.EnsureLayout(dir);
            ImgDir = DataDir.ImagesDir(dir);
            ThumbDir = DataDir.ThumbsDir(dir);
            db = new SqliteDb(DataDir.DbPath(dir));
            try
            {
                CreateSchema();
                // "clean" is written when Pulp closes the history and cleared while it is open. Anything else
                // (a crash, a kill, files copied around, another version) gets a full check before use.
                bool clean = GetMeta("clean") == "1" && GetMeta("schema") == SchemaVersion;
                if (verify || !clean) CheckHealth();
                SetMeta("schema", SchemaVersion);
                SetMeta("clean", "0");
            }
            catch { db.Dispose(); throw; }   // let go of the file, so a damaged one can be set aside
        }

        // true only for a file SQLite itself says is broken, never for "busy" or "access denied"
        public static bool IsDamaged(Exception ex) =>
            ex.Message.IndexOf("malformed", StringComparison.OrdinalIgnoreCase) >= 0
            || ex.Message.IndexOf("not a database", StringComparison.OrdinalIgnoreCase) >= 0;

        void CreateSchema()
        {
            db.Exec("PRAGMA auto_vacuum=INCREMENTAL");   // only takes effect on a new file
            db.Exec("PRAGMA journal_mode=WAL");
            db.Exec("PRAGMA synchronous=NORMAL");
            db.Exec("PRAGMA temp_store=MEMORY");
            db.Exec("PRAGMA cache_size=-4000");          // ~4 MB page cache, keeps RAM low
            db.Exec(@"CREATE TABLE IF NOT EXISTS items(
                id INTEGER PRIMARY KEY,
                kind INTEGER NOT NULL,
                ts INTEGER NOT NULL,
                created INTEGER NOT NULL,
                pinned INTEGER NOT NULL DEFAULT 0,
                hash TEXT NOT NULL,
                text TEXT,
                html BLOB,
                rtf BLOB,
                rich INTEGER NOT NULL DEFAULT 0,
                original TEXT,
                app TEXT,
                img TEXT,
                w INTEGER NOT NULL DEFAULT 0,
                h INTEGER NOT NULL DEFAULT 0,
                bytes INTEGER NOT NULL DEFAULT 0,
                lines INTEGER NOT NULL DEFAULT 0,
                len INTEGER NOT NULL DEFAULT 0,
                ocr INTEGER NOT NULL DEFAULT 0,
                is_hidden INTEGER NOT NULL DEFAULT 0)");
            EnsureColumns();   // a table made by something older gets what is missing before the indexes need it
            db.Exec("CREATE UNIQUE INDEX IF NOT EXISTS ix_hash ON items(hash)");
            db.Exec("CREATE INDEX IF NOT EXISTS ix_order ON items(pinned, ts)");
            db.Exec("CREATE INDEX IF NOT EXISTS ix_kind ON items(kind, pinned, ts)");
            db.Exec("CREATE INDEX IF NOT EXISTS ix_rich ON items(ts) WHERE rich=1");
            db.Exec("CREATE TABLE IF NOT EXISTS meta(k TEXT PRIMARY KEY, v TEXT)");
        }

        // Every column the code reads must exist, whatever wrote the table first (an older Pulp, a half-finished copy).
        static readonly string[][] Columns =
        {
            new[] { "kind", "INTEGER NOT NULL DEFAULT 0" }, new[] { "ts", "INTEGER NOT NULL DEFAULT 0" }, new[] { "created", "INTEGER NOT NULL DEFAULT 0" },
            new[] { "pinned", "INTEGER NOT NULL DEFAULT 0" }, new[] { "hash", "TEXT" }, new[] { "text", "TEXT" }, new[] { "html", "BLOB" },
            new[] { "rtf", "BLOB" }, new[] { "rich", "INTEGER NOT NULL DEFAULT 0" }, new[] { "original", "TEXT" }, new[] { "app", "TEXT" },
            new[] { "img", "TEXT" }, new[] { "w", "INTEGER NOT NULL DEFAULT 0" }, new[] { "h", "INTEGER NOT NULL DEFAULT 0" },
            new[] { "bytes", "INTEGER NOT NULL DEFAULT 0" }, new[] { "lines", "INTEGER NOT NULL DEFAULT 0" }, new[] { "len", "INTEGER NOT NULL DEFAULT 0" },
            new[] { "ocr", "INTEGER NOT NULL DEFAULT 0" }, new[] { "is_hidden", "INTEGER NOT NULL DEFAULT 0" },
        };

        void EnsureColumns()
        {
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (db.Gate)
                using (var st = db.Prepare("PRAGMA table_info(items)"))
                    while (st.Step()) have.Add(st.Text(1));
            foreach (var c in Columns)
                if (!have.Contains(c[0])) db.Exec("ALTER TABLE items ADD COLUMN " + c[0] + " " + c[1]);
        }

        bool IntegrityOk()
        {
            try
            {
                lock (db.Gate)
                    using (var st = db.Prepare("PRAGMA integrity_check(1)"))
                        return st.Step() && st.Text(0) == "ok";
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        // Tables and indexes must agree: a filter that reads an index while the table says something else shows the
        // wrong rows. Rebuilds every index first (cheap, loses nothing); only a file that is still broken throws,
        // and the caller sets that one aside and salvages what it can (App.OpenStore).
        void CheckHealth()
        {
            if (IntegrityOk()) return;
            Log.Crash(new InvalidDataException("The history failed its integrity check; rebuilding its indexes."));
            Reindex();
            if (!IntegrityOk()) throw new InvalidDataException("database disk image is malformed (integrity check still failing after REINDEX)");
            Repaired = true;
        }

        public void Reindex()
        {
            lock (db.Gate)
            {
                db.Exec("REINDEX");
                try { db.Exec("PRAGMA wal_checkpoint(PASSIVE)"); } catch { }
            }
        }

        // Copies every readable clip from a damaged history (closed, set aside) into this one, a block of ids at a time,
        // so one bad page costs only the clips on it. Returns how many were copied.
        public long Salvage(string brokenDb)
        {
            long copied = 0;
            string cols = string.Join(", ", Columns.Select(c => c[0]));
            try
            {
                lock (db.Gate)
                {
                    db.Exec("ATTACH DATABASE ? AS broken", brokenDb);
                    try
                    {
                        long max = 0;
                        try { max = db.Scalar("SELECT max(id) FROM broken.items NOT INDEXED"); } catch (Exception ex) { Log.Crash(ex); }
                        const int Block = 200;
                        for (long lo = 0; lo <= max; lo += Block)
                        {
                            try
                            {
                                copied += db.Exec("INSERT OR IGNORE INTO main.items(id, " + cols + ") SELECT id, " + cols
                                    + " FROM broken.items NOT INDEXED WHERE id>=? AND id<? AND hash IS NOT NULL", lo, lo + Block);
                            }
                            catch (Exception ex) { Log.Crash(ex); }
                        }
                    }
                    finally { try { db.Exec("DETACH DATABASE broken"); } catch (Exception ex) { Log.Crash(ex); } }
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
            return copied;
        }

        // on exit and before moving, switching or restoring: everything in the -wal goes into the database,
        // then every handle is closed
        public void FlushAndClose()
        {
            lock (db.Gate)   // waits for a query running on another thread
            {
                if (db.IsClosed) return;
                try { db.Exec("INSERT OR REPLACE INTO meta(k, v) VALUES('clean', '1')"); } catch (Exception ex) { Log.Crash(ex); }
                try { db.Exec("PRAGMA wal_checkpoint(TRUNCATE)"); } catch (Exception ex) { Log.Crash(ex); }   // the -wal is moved too, so nothing is lost
                db.Dispose();
            }
        }

        public void Dispose() => db.Dispose();

        // ------------------------------------------------------------ database files that aren't open
        // Puts everything waiting in the -wal into the database file itself (closing then removes the -wal and -shm).
        // False if there is no file or it couldn't all be written; the companions then still have to travel with it.
        public static bool Checkpoint(string dbPath)
        {
            if (!File.Exists(dbPath)) return false;
            try
            {
                using (var d = new SqliteDb(dbPath))
                using (var st = d.Prepare("PRAGMA wal_checkpoint(TRUNCATE)"))
                    return st.Step() && st.Long(0) == 0;
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        // How many clips a history file holds (its -wal included), or -1 if it isn't a readable Pulp history.
        // It looks at a temporary copy, so the original is never changed.
        public static long CountItems(string dbPath)
        {
            string tmp = null;
            try
            {
                var head = new byte[15];
                using (var f = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    if (f.Read(head, 0, head.Length) != head.Length || Encoding.ASCII.GetString(head) != "SQLite format 3") return -1;
                tmp = Path.Combine(Path.GetTempPath(), "Pulp-look-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
                string copy = Path.Combine(tmp, "history.db");
                File.Copy(dbPath, copy);
                if (File.Exists(dbPath + "-wal")) File.Copy(dbPath + "-wal", copy + "-wal");
                using (var d = new SqliteDb(copy))
                    return d.Scalar("SELECT count(*) FROM items WHERE kind IS NOT NULL AND hash IS NOT NULL AND pinned IS NOT NULL");
            }
            catch { return -1; }
            finally { if (tmp != null) try { Directory.Delete(tmp, true); } catch { } }
        }

        // the picture files a closed history refers to
        public static HashSet<string> PictureNames(string dbPath)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var d = new SqliteDb(dbPath))
                using (var st = d.Prepare("SELECT img FROM items WHERE img IS NOT NULL"))
                    while (st.Step()) names.Add(st.Text(0));
            }
            catch (Exception ex) { Log.Crash(ex); }
            return names;
        }

        public static string Sha1(byte[] data)
        {
            using (var sha = SHA1.Create())
            {
                var h = sha.ComputeHash(data);
                var sb = new StringBuilder(40);
                foreach (var b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static string TextHash(string text) => "t:" + Sha1(Encoding.UTF8.GetBytes(text));
        static string FilesHash(string[] paths) => "f:" + Sha1(Encoding.UTF8.GetBytes(string.Join("\n", paths).ToLowerInvariant()));

        static int CountLines(string s)
        {
            int n = 1;
            for (int i = 0; i < s.Length; i++) if (s[i] == '\n') n++;
            if (s.EndsWith("\n")) n--;
            return Math.Max(1, n);
        }

        // ------------------------------------------------------------ writes
        // insert or bump to the top; returns the row id
        long Upsert(string hash, Kind kind, string text, byte[] html, byte[] rtf, string app, string original,
                    string img = null, int w = 0, int h = 0, long bytes = 0)
        {
            long now = Now;
            lock (db.Gate)
            {
                long id = 0;
                using (var st = db.Prepare("SELECT id FROM items WHERE hash=?"))
                {
                    st.Bind(hash);
                    if (st.Step()) id = st.Long(0);
                }
                bool rich = html != null || rtf != null;
                int lines = text == null ? 0 : CountLines(text), len = text?.Length ?? 0;
                if (id != 0)
                {
                    if (kind == Kind.Image)
                        db.Exec("UPDATE items SET ts=?, app=coalesce(?, app) WHERE id=?", now, app, id);
                    else
                        db.Exec("UPDATE items SET ts=?, kind=?, app=coalesce(?, app), html=?, rtf=?, rich=?, original=coalesce(?, original) WHERE id=?",
                            now, (int)kind, app, html, rtf, rich, original, id);
                    return id;
                }
                db.Exec(@"INSERT INTO items(kind, ts, created, hash, text, html, rtf, rich, original, app, img, w, h, bytes, lines, len)
                          VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
                    (int)kind, now, now, hash, text, html, rtf, rich, original, app, img, w, h, bytes, lines, len);
                return db.LastId;
            }
        }

        public long AddText(string text, Kind kind, byte[] html, byte[] rtf, string app, string original = null)
            => Upsert(TextHash(text), kind, text, html, rtf, app, original);

        public long AddFiles(string[] paths, string app)
            => Upsert(FilesHash(paths), Kind.Files, string.Join("\n", paths), null, null, app, null);

        public long FindHash(string hash) => db.Scalar("SELECT id FROM items WHERE hash=?", hash);

        public long AddImage(string pixelHash, string img, int w, int h, long bytes, string app)
            => Upsert("i:" + pixelHash, Kind.Image, null, null, null, app, null, img, w, h, bytes);

        public void Touch(long id) => db.Exec("UPDATE items SET ts=? WHERE id=?", Now, id);

        public void SetPinned(long id, bool pin) => db.Exec("UPDATE items SET pinned=? WHERE id=?", pin, id);

        public void SetHidden(long id, bool hidden) => db.Exec("UPDATE items SET is_hidden=? WHERE id=?", hidden, id);

        public void SetOriginal(long id, string original) => db.Exec("UPDATE items SET original=? WHERE id=?", original, id);

        public void Delete(long id)
        {
            string img = null;
            lock (db.Gate)
            {
                using (var st = db.Prepare("SELECT img FROM items WHERE id=?")) { st.Bind(id); if (st.Step()) img = st.Text(0); }
                db.Exec("DELETE FROM items WHERE id=?", id);
            }
            DeleteImageFiles(img);
        }

        // removes everything that isn't pinned; returns how many went
        public int ClearUnpinned()
        {
            var imgs = new List<string>();
            int n;
            lock (db.Gate)
            {
                using (var st = db.Prepare("SELECT img FROM items WHERE pinned=0 AND img IS NOT NULL"))
                    while (st.Step()) imgs.Add(st.Text(0));
                n = db.Exec("DELETE FROM items WHERE pinned=0");
            }
            foreach (var i in imgs) DeleteImageFiles(i);
            try { db.Exec("PRAGMA incremental_vacuum"); } catch { }
            return n;
        }

        public void DeleteImageFiles(string img)
        {
            if (string.IsNullOrEmpty(img)) return;
            try { File.Delete(Path.Combine(ImgDir, img)); } catch { }
            try { File.Delete(Path.Combine(ThumbDir, img)); } catch { }
        }

        public string ImagePath(string img) => Path.Combine(ImgDir, img);
        public string ThumbPath(string img) => Path.Combine(ThumbDir, img);

        // Resolves an image's on-disk path across the 1.7+ Clipboard Images layout, legacy relative/absolute paths, and thumbnail fallback.
        public string ResolveImagePath(string img) => ResolveImagePath(Dir, ImgDir, ThumbDir, img);

        public static string ResolveImagePath(string dir, string imgDir, string thumbDir, string img)
        {
            if (string.IsNullOrWhiteSpace(img)) return "";
            string trimmed = img.Trim();
            string direct = Path.Combine(imgDir, trimmed);
            if (File.Exists(direct)) return direct;
            if (Path.IsPathRooted(trimmed) && File.Exists(trimmed)) return trimmed;
            string name = Path.GetFileName(trimmed);
            if (!string.IsNullOrEmpty(name))
            {
                string inImgDir = Path.Combine(imgDir, name);
                if (File.Exists(inImgDir)) return inImgDir;
                if (!string.IsNullOrEmpty(dir))
                {
                    string legacyImg = Path.Combine(dir, "images", name);
                    if (File.Exists(legacyImg)) return legacyImg;
                    string parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        string parentLegacy = Path.Combine(parent, "images", name);
                        if (File.Exists(parentLegacy)) return parentLegacy;
                    }
                }
                if (!string.IsNullOrEmpty(thumbDir))
                {
                    string thumb = Path.Combine(thumbDir, name);
                    if (File.Exists(thumb)) return thumb;
                }
            }
            return direct;
        }

        // ------------------------------------------------------------ reads
        const string Cols = "id, kind, ts, pinned, substr(text,1,400), app, img, w, h, bytes, lines, len, original, ocr, is_hidden";

        static Item ReadItem(Stmt st) => new Item
        {
            Id = st.Long(0), Kind = (Kind)st.Int(1), Ts = st.Long(2), Pinned = st.Long(3) != 0,
            Preview = st.Text(4) ?? "", App = st.Text(5), Img = st.Text(6),
            W = st.Int(7), H = st.Int(8), Bytes = st.Long(9), Lines = st.Int(10), Len = st.Int(11),
            Original = st.Text(12), HasOcr = st.Int(13) == 1, IsHidden = st.Int(14) != 0,
        };

        static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

        static readonly Dictionary<string, Kind> KindWords = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase)
        {
            { "is:image", Kind.Image }, { "is:img", Kind.Image }, { "is:link", Kind.Link }, { "is:file", Kind.Files }, { "is:text", Kind.Text },
        };

        // newest first, pinned on top; every word of the query must match somewhere
        public List<Item> List(string query, int offset, int limit) => List(query, offset, limit, true);

        List<Item> List(string query, int offset, int limit, bool mayRepair)
        {
            var where = new List<string>();
            var args = new List<object>();
            bool pinnedOnly = false;
            Kind? onlyKind = null;
            foreach (var w in (query ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (KindWords.TryGetValue(w, out Kind k)) { where.Add("kind=?"); args.Add((int)k); onlyKind = k; continue; }
                if (w.Equals("is:pinned", StringComparison.OrdinalIgnoreCase)) { pinnedOnly = true; continue; }
                // Hidden items never match text/original search queries so masked content cannot leak via search
                where.Add("((is_hidden=0 AND (text LIKE ? ESCAPE '\\' OR original LIKE ? ESCAPE '\\')) OR app LIKE ? ESCAPE '\\')");
                string p = "%" + EscapeLike(w) + "%";
                args.Add(p); args.Add(p); args.Add(p);
            }
            if (pinnedOnly) where.Add("pinned=1");
            string sql = "SELECT " + Cols + " FROM items" + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
                       + " ORDER BY pinned DESC, ts DESC, id DESC LIMIT ? OFFSET ?";
            args.Add(limit); args.Add(offset);
            var list = new List<Item>();
            lock (db.Gate)
                using (var st = db.Prepare(sql))
                {
                    st.Bind(args.ToArray());
                    while (st.Step()) list.Add(ReadItem(st));
                }
            // A filter must never show a row that doesn't belong to it. If the index behind it disagrees with the
            // table, rebuild the indexes once and ask again; whatever still doesn't fit is left out.
            bool wrong = list.Any(i => (onlyKind.HasValue && i.Kind != onlyKind.Value) || (pinnedOnly && !i.Pinned));
            if (wrong)
            {
                if (mayRepair)
                {
                    Log.Crash(new InvalidDataException("A filter returned rows that don't match it (\"" + query + "\"); rebuilding the indexes."));
                    Reindex();
                    return List(query, offset, limit, false);
                }
                list = list.Where(i => (!onlyKind.HasValue || i.Kind == onlyKind.Value) && (!pinnedOnly || i.Pinned)).ToList();
            }
            return list;
        }

        public Item GetItem(long id)
        {
            lock (db.Gate)
                using (var st = db.Prepare("SELECT " + Cols + " FROM items WHERE id=?"))
                {
                    st.Bind(id);
                    return st.Step() ? ReadItem(st) : null;
                }
        }

        public Full Get(long id)
        {
            lock (db.Gate)
                using (var st = db.Prepare("SELECT id, kind, text, html, rtf, img, original FROM items WHERE id=?"))
                {
                    st.Bind(id);
                    if (!st.Step()) return null;
                    return new Full { Id = st.Long(0), Kind = (Kind)st.Int(1), Text = st.Text(2), Html = st.Blob(3), Rtf = st.Blob(4), Img = st.Text(5), Original = st.Text(6) };
                }
        }

        public long Count() => db.Scalar("SELECT count(*) FROM items");
        public void ImageUsage(out long count, out long bytes)
        {
            lock (db.Gate)
                using (var q = db.Prepare("SELECT count(*), coalesce(sum(bytes),0) FROM items WHERE kind=3"))
                {
                    q.Step();
                    count = q.Long(0);
                    bytes = q.Long(1);
                }
        }
        public long ImageBytes() => db.Scalar("SELECT coalesce(sum(bytes),0) FROM items WHERE kind=3");

        public string GetMeta(string k)
        {
            lock (db.Gate) using (var st = db.Prepare("SELECT v FROM meta WHERE k=?")) { st.Bind(k); return st.Step() ? st.Text(0) : null; }
        }
        public void SetMeta(string k, string v) => db.Exec("INSERT OR REPLACE INTO meta(k, v) VALUES(?, ?)", k, v);

        // ------------------------------------------------------------ OCR bookkeeping (stage 3)
        public List<Item> PendingOcr(int limit)
        {
            var list = new List<Item>();
            lock (db.Gate)
                using (var st = db.Prepare("SELECT " + Cols + " FROM items WHERE kind=3 AND ocr=0 ORDER BY ts DESC LIMIT ?"))
                {
                    st.Bind(limit);
                    while (st.Step()) list.Add(ReadItem(st));
                }
            return list;
        }
        public void SetOcr(long id, string text, int state) => db.Exec("UPDATE items SET text=?, ocr=? WHERE id=?", text, state, id);

        // ------------------------------------------------------------ limits + housekeeping
        // oldest unpinned images go first until the total fits the cap; pinned are never touched
        public int EnforceImageCap(long capBytes)
        {
            int removed = 0;
            long total = ImageBytes();
            while (total > capBytes)
            {
                var batch = new List<Tuple<long, string, long>>();
                lock (db.Gate)
                    using (var st = db.Prepare("SELECT id, img, bytes FROM items WHERE kind=3 AND pinned=0 ORDER BY ts ASC, id ASC LIMIT 50"))
                        while (st.Step()) batch.Add(Tuple.Create(st.Long(0), st.Text(1), st.Long(2)));
                if (batch.Count == 0) break;
                foreach (var b in batch)
                {
                    if (total <= capBytes) break;
                    db.Exec("DELETE FROM items WHERE id=?", b.Item1);
                    DeleteImageFiles(b.Item2);
                    total -= b.Item3;
                    removed++;
                }
            }
            return removed;
        }

        public void Maintain(int maxItems, int keepRich)
        {
            // text/link/file history cap (images have their own size cap)
            db.Exec("DELETE FROM items WHERE id IN (SELECT id FROM items WHERE pinned=0 AND kind<>3 ORDER BY ts DESC, id DESC LIMIT -1 OFFSET ?)", maxItems);
            // keep formatting (HTML/RTF) only for recent items and pins, so the file stays small
            db.Exec("UPDATE items SET html=NULL, rtf=NULL, rich=0 WHERE rich=1 AND pinned=0 AND id NOT IN (SELECT id FROM items WHERE rich=1 ORDER BY ts DESC, id DESC LIMIT ?)", keepRich);
            try { db.Exec("PRAGMA incremental_vacuum(2000)"); } catch { }
        }

        // image files on disk that the database doesn't know (and rows whose file vanished)
        public void CleanOrphans()
        {
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var missing = new List<long>();
            lock (db.Gate)
                using (var st = db.Prepare("SELECT id, img FROM items WHERE kind=3"))
                    while (st.Step())
                    {
                        string img = st.Text(1);
                        if (string.IsNullOrEmpty(img)) { missing.Add(st.Long(0)); continue; }
                        known.Add(img);
                        if (!File.Exists(Path.Combine(ImgDir, img))) missing.Add(st.Long(0));
                    }
            foreach (var id in missing) db.Exec("DELETE FROM items WHERE id=?", id);
            foreach (var dir in new[] { ImgDir, ThumbDir })
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    string name = Path.GetFileName(f);
                    if (!DataDir.IsPulpPicture(name)) continue;   // never delete a file Pulp didn't make
                    bool old = (DateTime.Now - File.GetLastWriteTime(f)).TotalMinutes > 5; // don't race a save in progress
                    if (old && (!known.Contains(name) || name.EndsWith(".tmp"))) try { File.Delete(f); } catch { }
                }
        }
    }
}
