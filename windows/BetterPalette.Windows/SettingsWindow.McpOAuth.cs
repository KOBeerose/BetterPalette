// Settings → AI → MCP servers, a remote server's card: its OAuth sign-in (McpOAuth.cs). A line saying whether it is
// signed in or needs a sign-in, Sign in (the browser opens; the card waits for the redirect) and Sign out, and an
// optional client ID for servers that don't register clients themselves. Nothing here shows a token.

using System.Windows;
using System.Windows.Controls;

namespace BetterPalette;

public partial class SettingsWindow
{
    private UIElement[] McpOAuthFields(McpServerConfig server, TextBlock status)
    {
        var id = server.Id;
        McpServerConfig Current() => Settings.Data.McpServers.FirstOrDefault(x => x.Id == id) ?? server;
        var line = Caption(McpOAuth.Describe(server));
        Button? signOut = null;
        var signIn = Plain("Sign in", async () =>
        {
            var current = Current();
            line.Text = "Finish signing in in your browser…";
            try
            {
                await McpOAuth.SignIn(current);
            }
            catch (McpException e)
            {
                line.Text = "⚠ " + e.Message;
                return;
            }
            line.Text = McpOAuth.Describe(current);
            signOut!.IsEnabled = true;
            status.Text = "Connecting…";
            McpHub.Shared.Stop(id); // the next connection carries the token
            await McpHub.Shared.ToolsAsync(current);
            status.Text = McpStatus(current);
        });
        signOut = Plain("Sign out", async () =>
        {
            var current = Current();
            await McpOAuth.SignOut(current);
            line.Text = McpOAuth.Describe(current);
            signOut!.IsEnabled = false;
            status.Text = McpStatus(current);
        });
        signOut.IsEnabled = McpOAuth.IsSignedIn(server);
        signIn.Margin = new Thickness(0);

        var client = McpOAuth.ConfiguredClient(id);
        var clientId = new TextBox { Width = 170, Margin = new Thickness(0, 2, 0, 6), Text = client?.ClientId ?? "" };
        var secret = new PasswordBox { Width = 150, Margin = new Thickness(8, 2, 0, 6) };
        var loopback = new CheckBox { Content = "127.0.0.1 redirect", IsChecked = client?.Loopback == true, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var clientNote = Caption(client == null ? "No client ID: BetterPalette registers itself with the server." : "Client ID set" + (client.ClientSecret != null ? " (with a secret)." : "."));
        return new UIElement[]
        {
            Caption("OAuth"),
            line,
            Horizontal(signIn, signOut),
            Caption("OAuth client ID, only for a server that doesn't register clients (redirect betterpalette://oauth/mcp, or http://127.0.0.1/callback on any port). Secret optional, kept in secrets.dat."),
            Horizontal(clientId, secret, loopback, Plain("Set", () =>
            {
                var keep = secret.Password.Length > 0 ? secret.Password : McpOAuth.ConfiguredClient(id)?.ClientSecret;
                McpOAuth.SetConfiguredClient(id, clientId.Text, keep, loopback.IsChecked == true);
                secret.Clear();
                var now = McpOAuth.ConfiguredClient(id);
                clientNote.Text = now == null ? "No client ID: BetterPalette registers itself with the server." : "Client ID set" + (now.ClientSecret != null ? " (with a secret)." : ".");
            })),
            clientNote,
        };
    }
}
