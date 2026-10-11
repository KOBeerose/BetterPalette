// Settings → AI, the Windows-first parts (ROADMAP 5.3, 5.6, 5.7): "Check" for the provider above (one tiny
// request), more models for the picker, other providers with their own endpoint, models and key, chat history,
// and a remote MCP server's address and headers. Built in code into the AI page's sections, with the cards, rows
// and styles SettingsWindow.Ai.cs uses. Keys and header values go to secrets.dat (DPAPI), never to settings.json.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BetterPalette;

public partial class SettingsWindow
{
    private IEnumerable<SettingsCard> ModelCards(SettingsData s)
    {
        var policy = ManagedPolicy.Current;
        var check = Card("Check the connection", "",
            "One tiny request to the provider above: says whether the endpoint, the model and the key work.",
            "check test connection key verify works endpoint status");
        check.Content = CheckButton(() => "", text => check.Description = text);
        yield return check;

        var models = Box(string.Join(", ", s.AiModels), t => Change(n => n.AiModels = AiModels.Split(t)));
        models.Width = 320;
        models.IsEnabled = !policy.LocksAiModel;
        yield return Card("More models", "",
            policy.LocksAiModel ? ManagedPolicy.Note : "Other models of the provider above, separated by commas. Ctrl+M in a chat picks one; so can an AI command.",
            "models picker list choose switch gpt claude llama", models);

        var list = new StackPanel();
        foreach (var p in s.ExtraProviders)
        {
            var id = p.Id;
            var keyName = p.KeyName;
            if (policy.IsManagedProvider(id))
            {
                list.Children.Add(ManagedProviderRow(p, policy)); // read-only (SettingsWindow.Ops.cs)
                continue;
            }
            void Edit(Action<AiProviderConfig> f) => Change(n => { if (n.ExtraProviders.FirstOrDefault(x => x.Id == id) is { } x) f(x); });
            var kind = new ComboBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 6) };
            foreach (var name in AiProviders.All.Where(a => a != "none")) kind.Items.Add(new ComboBoxItem { Content = AiProviders.Label(name), Tag = name });
            kind.SelectedIndex = Math.Max(0, Array.IndexOf(AiProviders.All, AiProviders.Normalize(p.Provider)) - 1);
            kind.SelectionChanged += (_, _) => { if (kind.SelectedItem is ComboBoxItem item) ChangeAndRebuild(n => { if (n.ExtraProviders.FirstOrDefault(x => x.Id == id) is { } x) x.Provider = (string)item.Tag; }); };
            var status = Caption(SecretStore.Has(keyName) ? "A key is saved (sealed with DPAPI)." : AiProviders.NeedsKey(p.Provider) ? "No key saved yet." : "No key needed.");
            var key = new PasswordBox { Width = 220, Margin = new Thickness(0, 2, 0, 6) };
            var first = p.Models.FirstOrDefault(m => m.Trim().Length > 0) ?? "";
            var fields = Vertical(
                Caption("Name (a model is written model@Name)"), Box(p.Name, t => Edit(x => x.Name = t.Trim().Replace("@", ""))),
                Caption("Kind"), kind,
                Caption($"Base URL (empty: {AiProviders.DefaultBaseUrl(p.Provider)})"), Box(p.BaseUrl, t => Edit(x => x.BaseUrl = t.Trim()), mono: true),
                Caption("Models, separated by commas"), Box(string.Join(", ", p.Models), t => Edit(x => x.Models = AiModels.Split(t))),
                Caption("API key, kept in secrets.dat"),
                Horizontal(key,
                    Plain("Save", () =>
                    {
                        if (key.Password.Trim().Length == 0) return;
                        SecretStore.Set(keyName, key.Password.Trim());
                        key.Clear();
                        status.Text = "A key is saved (sealed with DPAPI).";
                    }),
                    Plain("Remove", () => { SecretStore.Set(keyName, null); key.Clear(); status.Text = "No key saved."; }),
                    CheckButton(() =>
                    {
                        var now = Settings.Data.ExtraProviders.FirstOrDefault(x => x.Id == id);
                        return now == null ? "" : AiModels.Reference(now, now.Models.FirstOrDefault(m => m.Trim().Length > 0) ?? "");
                    }, text => status.Text = text)),
                status);
            list.Children.Add(Row(fields, Glyph("", "Delete", () =>
            {
                SecretStore.Set(keyName, null);
                ChangeAndRebuild(n => n.ExtraProviders.RemoveAll(x => x.Id == id));
            })));
        }
        if (s.ExtraProviders.Count == 0) list.Children.Add(Caption("None. The provider above is the only one."));
        bool pinned = policy.LocksAiProvider || policy.LocksAiBaseUrl;
        var add = Accent("Add provider", () => ChangeAndRebuild(n => n.ExtraProviders.Add(new AiProviderConfig { Name = UniqueProviderName(n), Provider = "openai" })));
        add.IsEnabled = !pinned;
        yield return Card("Other providers", "",
            pinned ? ManagedPolicy.Note + (policy.OrgProviders.Count > 0 ? ": only the provider above and your organization's are used." : ": only the provider above is used.")
                   : "More endpoints beside the one above, each with its own models and key: a local Ollama next to a hosted one, or two accounts. Their models join the picker (Ctrl+M in a chat).",
            "providers several multiple second endpoint openrouter ollama anthropic openai account",
            add, list);

        yield return Card("Keep chat history", "",
            $"Ask AI conversations are saved on this PC, for your account only, in {ChatStore.Folder} (never in settings backups; screenshots aren't kept). Ctrl+H in a chat, or “AI Chats”, lists them. At most {ChatStore.MaxChats} are kept: the oldest unpinned go first.",
            "chat history conversations saved keep delete chats list",
            Horizontal(
                Plain("Delete all…", () =>
                {
                    if (MessageBox.Show(this, "Delete every saved chat, pinned ones too?", "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
                    int gone = ChatStore.Shared.DeleteAll(keepPinned: false);
                    MessageBox.Show(this, gone == 0 ? "There were no saved chats." : $"Deleted {gone} chat{(gone == 1 ? "" : "s")}.", "BetterPalette", MessageBoxButton.OK, MessageBoxImage.Information);
                }),
                new FrameworkElement { Width = 12 },
                Switch(s.AiChatHistory, on => Change(n => n.AiChatHistory = on))));
    }

    private static string UniqueProviderName(SettingsData s)
    {
        for (int i = 2; ; i++)
        {
            var name = "Provider " + i;
            if (!s.ExtraProviders.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) return name;
        }
    }

    /// <summary>"Check": AiChat.Check for the model `reference` gives ("" is the provider above), the answer to `report`.</summary>
    private Button CheckButton(Func<string> reference, Action<string> report)
    {
        Button? button = null;
        button = Plain("Check", async () =>
        {
            button!.IsEnabled = false;
            report("Checking…");
            var (ok, message) = await AiChat.Check(reference());
            report((ok ? "✓ " : "⚠ ") + message);
            button.IsEnabled = true;
        });
        return button;
    }

    /// <summary>A remote MCP server's fields: its address, and its request headers (names shown, values never).</summary>
    private UIElement[] RemoteMcpFields(McpServerConfig server, Action<Action<McpServerConfig>> edit, TextBlock status)
    {
        var id = server.Id;
        var headers = server.Headers();
        var names = Caption(headers.Count == 0 ? "No headers." : "Set: " + string.Join(", ", headers.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase)));
        var name = new TextBox { Width = 170, Margin = new Thickness(0, 2, 0, 6), Text = headers.Count == 0 ? "Authorization" : "" };
        var value = new PasswordBox { Width = 230, Margin = new Thickness(8, 2, 0, 6) };
        return new UIElement[]
        {
            Caption("URL (streamable HTTP; the older HTTP+SSE is tried when the server refuses it)"),
            Box(server.Url, t => edit(x => x.Url = t.Trim()), mono: true),
            Caption("Headers, kept in secrets.dat: a name and its value (Authorization: Bearer …). An empty value removes it."),
            Horizontal(name, value, Plain("Set", () =>
            {
                var key = name.Text.Trim().TrimEnd(':').Trim();
                if (key.Length == 0) return;
                var current = (Settings.Data.McpServers.FirstOrDefault(x => x.Id == id) ?? server).Headers();
                if (value.Password.Length == 0) current.Remove(key); else current[key] = value.Password;
                server.SetHeaders(current);
                McpHub.Shared.Stop(id); // the next connection uses the new headers
                value.Clear();
                names.Text = current.Count == 0 ? "No headers." : "Set: " + string.Join(", ", current.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
                status.Text = McpStatus(server) + " · headers saved";
            })),
            names,
        }.Concat(McpOAuthFields(server, status)).ToArray(); // SettingsWindow.McpOAuth.cs: Sign in / Sign out
    }
}
