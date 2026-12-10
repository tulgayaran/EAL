using System;
using SuperLig.Core.Net;
using UnityEngine.UIElements;

namespace SuperLig.Game
{
    /// <summary>
    /// GÜNCELLEME PENCERESİ (karar; tasarım §10.6 — güncellemeyi host verir). Host, katılan menajerin kurulumu kendisininkinden farklıysa güncelleme önerir (NetClient.UpdateOffered):
    /// soru penceresi host'un ve bu kopyanın sürümünü, dosya sayısını ve boyunu söyler. Her fark zorunludur (karar: oyundaki herkesin dosyaları host'unkiyle aynı): Update / Cancel — Cancel katılmadan
    /// bağlantıyı kapatır ve otomatik yeniden bağlanmayı durdurur (GameBootstrap.UpdateDeclined). Update: indirme penceresi (kapatılamaz) — ilerleme çubuğu ve "4.2 MB / 18.0 MB";
    /// dosyaların hepsi inip doğrulanınca "Restarting…" ve oyun kapanır, komut dosyası dosyaları yerine koyup oyunu yeniden açar (GameBootstrap.RunUpdateAndQuit). Hata olursa neden yazılır, CLOSE.
    /// Bu kopya güncellenemiyorsa (GameBootstrap.UpdateBlocked — Mac'te geçici yerden çalışan uygulama) soru yerine nedeni ve OK: katılmaz.
    /// </summary>
    public static class UpdatePrompt
    {
        public static void Show(NetClient client, NetClient.UpdateOffer o)
        {
            var ui = UIShell.Instance;
            if (ui == null || client == null || o == null) { client?.DeclineUpdate(); return; }
            string files = $"{o.Needed.Count} file{(o.Needed.Count == 1 ? "" : "s")} ({NetUpdate.Size(o.Bytes)})";
            string q = o.Required ? "The host runs a newer version of the game." : "The host's game files differ from yours.";   // Required = protokol farklı (yalnız soru metni; güncelleme her durumda zorunlu)
            void Off() { GameBootstrap.UpdateDeclined = true; client.DeclineUpdate(); }
            if (GameBootstrap.UpdateBlocked != null) { ui.Confirm("UPDATE", q, GameBootstrap.UpdateBlocked, Off, "OK", null, Off); return; }   // Mac: geçici yerden çalışan kopya güncellenemez — nedeni söylenir, katılmaz
            string body = $"Host: {o.HostVersion}   ·   You: {NetProtocol.GameVersion}\nDownload {files} from the host and restart the game?\nYou cannot join without it.";
            ui.Confirm("UPDATE", q, body, () => Download(client, o), "Update", "Cancel", Off);
        }

        private static void Download(NetClient client, NetClient.UpdateOffer o)
        {
            client.AcceptUpdate();
            var card = new VisualElement(); card.AddToClassList("modal-card");
            var t = new Label("UPDATING"); t.AddToClassList("modal-title"); card.Add(t);
            var msg = new Label("Downloading from the host…"); msg.AddToClassList("modal-question"); card.Add(msg);
            var bar = new VisualElement(); bar.AddToClassList("upd-bar");
            var fill = new VisualElement(); fill.AddToClassList("upd-fill"); bar.Add(fill); card.Add(bar);
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("modal-actions"); row.style.display = DisplayStyle.None;
            var close = new Button(() => UIShell.Instance?.CloseModal()) { text = "CLOSE" }; close.AddToClassList("setup-btn"); close.AddToClassList("compact"); row.Add(close);
            card.Add(row);
            UIShell.Instance.ShowModal(card, dismissable: false);
            void Fail(string why) { msg.text = why; row.style.display = DisplayStyle.Flex; }
            IVisualElementScheduledItem tick = null;
            tick = card.schedule.Execute(() =>
            {
                if (client.UpdateError != null) { tick.Pause(); Fail("Update failed: " + client.UpdateError); return; }
                if (client.UpdateReady)
                {
                    tick.Pause(); fill.style.width = Length.Percent(100); msg.text = "Restarting…";
                    card.schedule.Execute(() => { var err = GameBootstrap.Instance?.RunUpdateAndQuit(); if (err != null) Fail(err); }).ExecuteLater(400);
                    return;
                }
                if (!client.Connected) { tick.Pause(); Fail("Update failed: the connection to the host was lost."); return; }
                double f = o.Bytes <= 0 ? 1 : (double)client.UpdateReceived / o.Bytes;
                fill.style.width = Length.Percent((float)(100 * Math.Min(1, f)));
                msg.text = $"Downloading from the host — {NetUpdate.Size(client.UpdateReceived)} / {NetUpdate.Size(o.Bytes)}";
            }).Every(100);
        }
    }
}
