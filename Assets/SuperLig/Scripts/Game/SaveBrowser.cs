using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SuperLig.Core.Save;
using UnityEngine.UIElements;

namespace SuperLig.Game
{
    /// <summary>
    /// Kayıt dosyaları listesi (kurulum ekranındaki LOAD GAME ve oyun içi LOAD): her satırda ad, kulüp · menajer, oyun tarihi, çevrimdışı/çevrimiçi (kaç menajer), kayıt zamanı;
    /// LOAD ve DELETE düğmeleri. Dosyalar GameBootstrap.SavesDir (Belgeler\SuperLig\Saves) altında "<ad>.slsave"; ad = dosya adı; klasör yolu listenin altında yazar. Bozuk dosya "unreadable" satırıyla listelenir (silinebilir).
    /// Yedekler (GameBootstrap.BackupsDir — her kayıtta kopyası yazılır): kaydı silinmiş yedek listede "BACKUP" etiketiyle görünür, yüklenebilir (sonraki SAVE onu yeniden Saves'e yazar), silinmez; DELETE yalnız kaydı siler, yedek kalır.
    /// </summary>
    public static class SaveBrowser
    {
        public sealed class Entry { public string Path; public string Name; public SaveGame.Header Header; public DateTime FileTime; public string Error; public bool Backup; }

        public static List<Entry> List()
        {
            var list = new List<Entry>();
            var dir = GameBootstrap.Instance?.SavesDir; var bdir = GameBootstrap.Instance?.BackupsDir;
            void Add(string f, bool backup)
            {
                var e = new Entry { Path = f, Name = System.IO.Path.GetFileNameWithoutExtension(f), FileTime = File.GetLastWriteTime(f), Backup = backup };
                try { e.Header = SaveGame.ReadHeader(f); } catch (Exception ex) { e.Error = ex.Message; }
                list.Add(e);
            }
            if (dir != null && Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "*" + SaveGame.Extension)) Add(f, false);
            if (bdir != null && Directory.Exists(bdir))   // kaydı silinmiş yedekler
                foreach (var f in Directory.GetFiles(bdir, "*" + SaveGame.Extension))
                    if (dir == null || !File.Exists(System.IO.Path.Combine(dir, System.IO.Path.GetFileName(f)))) Add(f, true);
            return list.OrderByDescending(e => e.FileTime).ToList();
        }

        /// <summary>Liste görünümü. onLoad(yol) yüklemeyi yapar; onChanged silme sonrası listeyi yeniden çizer.</summary>
        public static VisualElement Build(Action<string> onLoad, Action onChanged)
        {
            var box = new VisualElement(); box.AddToClassList("save-list");
            var entries = List();
            if (entries.Count == 0) { var none = new Label("No saved games."); none.AddToClassList("setup-note"); box.Add(none); box.Add(FolderNote()); return box; }
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("save-scroll");
            foreach (var e in entries)
            {
                var row = new VisualElement(); row.AddToClassList("save-row");
                var info = new VisualElement(); info.style.flexGrow = 1; info.style.flexShrink = 1;
                var nameRow = new VisualElement(); nameRow.style.flexDirection = FlexDirection.Row; nameRow.style.alignItems = Align.Center;
                var name = new Label(e.Name); name.AddToClassList("save-name"); nameRow.Add(name);
                if (e.Backup) { var tag = new Label("BACKUP"); tag.AddToClassList("save-backup"); nameRow.Add(tag); }   // kaydı silinmiş yedek
                info.Add(nameRow);
                string sub;
                if (e.Header == null) sub = "unreadable — " + e.Error;
                else if (e.Header.Version >= 14)
                {
                    string mode = e.Header.Online ? $"Online · {e.Header.HumanCount} managers" : "Offline";
                    string date = DateTime.TryParse(e.Header.Date, out var gd) ? gd.ToString("d MMM yyyy", UIShell.UiCulture) : e.Header.Date;
                    sub = $"{e.Header.Club} · {e.Header.Manager} · {date} · {mode}";
                }
                else sub = e.Header.Description + " · (older save)";
                var subL = new Label(sub); subL.AddToClassList("save-sub"); info.Add(subL);
                var when = new Label("saved " + e.FileTime.ToString("d MMM yyyy HH:mm", UIShell.UiCulture)); when.AddToClassList("save-when"); info.Add(when);
                row.Add(info);
                var load = new Button(() => onLoad(e.Path)) { text = "LOAD  ▶" }; load.AddToClassList("setup-btn"); load.AddToClassList("compact"); load.SetEnabled(e.Header != null); row.Add(load);
                if (!e.Backup)   // yedek silinmez (oyundan)
                {
                    var del = new Button(() =>
                    {
                        UIShell.Instance.Confirm("Delete save", $"Delete \"{e.Name}\"?", "A backup stays in the Backups folder.", () => { try { File.Delete(e.Path); } catch { } onChanged?.Invoke(); }, "Delete", "Keep");
                    }) { text = "DELETE" }; del.AddToClassList("tool-btn"); del.style.marginLeft = 6; row.Add(del);
                }
                scroll.Add(row);
            }
            box.Add(scroll);
            box.Add(FolderNote());
            return box;
        }

        /// <summary>Kayıt klasörünün yolu (test edenler dosyayı bulup gönderebilsin).</summary>
        private static Label FolderNote()
        {
            var l = new Label("Folder: " + (GameBootstrap.Instance?.SavesDir ?? "") + "   ·   Backups: " + (GameBootstrap.Instance?.BackupsDir ?? "")) { tooltip = "Save files live here; every save also writes a copy to the Backups folder; match logs are in the MatchLogs folder" };
            l.AddToClassList("setup-note"); l.style.marginTop = 6; l.style.opacity = 0.7f; l.style.unityFontStyleAndWeight = UnityEngine.FontStyle.Normal; l.style.fontSize = 11;
            return l;
        }

        /// <summary>Dosya adı olarak kullanılamayacak karakterleri temizler.</summary>
        public static string Sanitize(string name)
        {
            var bad = System.IO.Path.GetInvalidFileNameChars();
            var s = new string((name ?? "").Trim().Select(ch => bad.Contains(ch) ? '_' : ch).ToArray());
            return string.IsNullOrWhiteSpace(s) ? "save" : s;
        }
    }
}
