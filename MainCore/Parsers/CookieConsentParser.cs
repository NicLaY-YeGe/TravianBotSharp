namespace MainCore.Parsers
{
    public static class CookieConsentParser
    {
        // Consent Manager Provider (CMP) "Consent to Cookies and Data Processing" overlay.
        // It can appear on top of any page at any time and, because ChromeBrowser.Click()
        // clicks by screen coordinate rather than by DOM node, it silently swallows clicks
        // meant for whatever real button happens to sit underneath it — with no exception,
        // so the calling command thinks the click succeeded.
        public const string AcceptButtonSelector = ".cmpboxbtnyes";

        // 2026-12-05: one JS function shared by the per-task command and the page-level watcher below.
        // Looks for a VISIBLE "Accept all" button in (a) the open shadow root of any element whose id
        // starts with "cmp" (#cmpwrapper is the known one, the prefix survives a rename) and (b) the
        // plain document, and clicks it. Returns true when it clicked. Both CMP variants seen live
        // (desktop "Consent to Cookies & Data processing" and the "app experience" one with the close
        // X) carry `.cmpboxbtnyes`, in a shadow root or not.
        public const string TickFunction = @"
function tbsCmpTick() {
  try {
    var btn = null;
    var hosts = document.querySelectorAll('[id^=cmp]');
    for (var i = 0; i < hosts.length && !btn; i++) {
      var root = hosts[i].shadowRoot;
      if (root) btn = root.querySelector('.cmpboxbtnyes');
    }
    if (!btn) btn = document.querySelector('.cmpboxbtnyes');
    if (!btn || btn.getClientRects().length === 0) return false;
    btn.click();
    return true;
  } catch (e) { return false; }
}
";

        // Function body for ExecuteJsScript (one look, right now).
        public const string DismissScript = TickFunction + "tbsCmpTick();";

        // Installed once per browser context (context.AddInitScript): runs in every new document of
        // the top frame, before the page's own scripts, and looks again every 400 ms. The CMP draws
        // its box a moment AFTER the page loaded and again after every full navigation, so the single
        // look at the start of a task (DismissCookieConsentCommand) can come too early - the box then
        // sits on the login form / the next page and swallows the clicks (2026-12-05, two accounts).
        public const string AutoAcceptInitScript =
            "(function () { if (window.top !== window) return; " + TickFunction + " setInterval(tbsCmpTick, 400); })();";

        public static HtmlNode? GetAcceptAllButton(HtmlDocument doc)
        {
            var button = doc.DocumentNode
                .Descendants("a")
                .FirstOrDefault(x => x.HasClass("cmpboxbtnyes"));
            return button;
        }
    }
}
