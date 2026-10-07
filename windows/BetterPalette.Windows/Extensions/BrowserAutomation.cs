// The UI Automation half of ExtensionBrowser: reads a browser window into ExtensionBrowser.UiNode trees. Read-only:
// properties are fetched through cache requests, and the only pattern used is TextPattern's GetText on the page; no
// element is selected, invoked, focused or given a value. Worker threads only (UIA calls into another process can
// block; a WPF UI thread must never make them).
//
// - Chrome(): the window's own UI, breadth-first like BrowserTab.FindAddressBar: one FindAll(Children) per element with
//   the properties cached, pages (Documents) kept as leaves and never entered, at most 2,000 elements, 22 levels, and it
//   stops at the deadline.
// - Page(): one cached Subtree request on the page's Document (one round trip; elements with no live reference), turned
//   into a tree of at most 60,000 elements.
// - Text(): the page's TextPattern document range, up to 4,000,000 characters.

using System.Windows.Automation;

namespace BetterPalette.Extensions;

internal static class BrowserAutomation
{
    private const int ChromeBudget = 2000, ChromeDepth = 22, PageBudget = 60_000;

    // UIA's AriaRole (30101) and AriaProperties (30102) aren't in WPF's managed client, but its own registry takes any
    // id the native UIA knows: registered through reflection once, and left out (roles then come from
    // LocalizedControlType alone) if a later .NET changes that.
    internal static readonly AutomationProperty? AriaRole = Extra(30101, "AutomationElementIdentifiers.AriaRoleProperty");
    internal static readonly AutomationProperty? AriaProperties = Extra(30102, "AutomationElementIdentifiers.AriaPropertiesProperty");

    private static AutomationProperty? Extra(int id, string name)
    {
        if (AutomationProperty.LookupById(id) is { } known) return known;
        try
        {
            var register = typeof(AutomationIdentifier).GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "Register" && m.GetParameters() is { Length: 3 } ps && ps[0].ParameterType.IsEnum && ps[1].ParameterType == typeof(int));
            if (register == null) return null;
            var property = Enum.ToObject(register.GetParameters()[0].ParameterType, 0); // AutomationIdType.Property
            return register.Invoke(null, new object[] { property, id, name }) as AutomationProperty ?? AutomationProperty.LookupById(id);
        }
        catch (Exception e) when (e is System.Reflection.TargetInvocationException or ArgumentException or MemberAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    private static CacheRequest Request(TreeScope scope, AutomationElementMode mode, bool page)
    {
        var cache = new CacheRequest { TreeScope = scope, AutomationElementMode = mode };
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.LocalizedControlTypeProperty);
        if (AriaRole != null) cache.Add(AriaRole);
        cache.Add(ValuePattern.ValueProperty);
        if (page)
        {
            if (AriaProperties != null) cache.Add(AriaProperties);
            cache.Add(AutomationElementIdentifiers.HeadingLevelProperty);
        }
        else
        {
            cache.Add(AutomationElement.ClassNameProperty);
            cache.Add(AutomationElement.AutomationIdProperty);
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.RuntimeIdProperty);
            cache.Add(SelectionItemPattern.IsSelectedProperty);
        }
        return cache;
    }

    private static string String(AutomationElement e, AutomationProperty p) =>
        e.GetCachedPropertyValue(p, true) is string s ? s : "";

    private static ExtensionBrowser.UiNode Describe(AutomationElement e, bool page)
    {
        var type = e.GetCachedPropertyValue(AutomationElement.ControlTypeProperty, true) is ControlType ct
            ? ct.ProgrammaticName.Replace("ControlType.", "", StringComparison.Ordinal) : "";
        var node = new ExtensionBrowser.UiNode
        {
            Type = type,
            Name = String(e, AutomationElement.NameProperty),
            Kind = String(e, AutomationElement.LocalizedControlTypeProperty).ToLowerInvariant(),
            Role = AriaRole != null ? String(e, AriaRole).ToLowerInvariant() : "",
            Value = String(e, ValuePattern.ValueProperty),
        };
        if (page)
        {
            node.Aria = AriaProperties != null ? String(e, AriaProperties) : "";
            // UIA's HeadingLevel (HeadingLevel_None is 80050, Level1 80051…), as an int or WPF's AutomationHeadingLevel.
            var heading = e.GetCachedPropertyValue(AutomationElementIdentifiers.HeadingLevelProperty, true);
            int level = heading is int raw && raw > 80050 && raw <= 80059 ? raw - 80050
                : heading is Enum named && int.TryParse(named.ToString().Replace("Level", "", StringComparison.Ordinal), out var n) ? n : 0;
            if (level > 0 && !node.Aria.Contains("level=", StringComparison.Ordinal)) node.Aria = $"level={level};" + node.Aria;
            return node;
        }
        node.Class = String(e, AutomationElement.ClassNameProperty);
        node.Id = String(e, AutomationElement.AutomationIdProperty);
        if (e.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true) is bool selected) node.Selected = selected;
        if (e.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty, true) is System.Windows.Rect r && !r.IsEmpty) node.Area = Math.Max(0, r.Width) * Math.Max(0, r.Height);
        if (e.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty, true) is int[] id) node.Key = string.Join(".", id);
        node.Native = e;
        return node;
    }

    /// <summary>The window's UI outside its pages, or null when it can't be read.</summary>
    public static ExtensionBrowser.UiNode? Chrome(IntPtr hwnd, DateTime deadline)
    {
        try
        {
            var cache = Request(TreeScope.Element, AutomationElementMode.Full, page: false);
            var element = AutomationElement.FromHandle(hwnd).GetUpdatedCache(cache);
            var root = Describe(element, page: false);
            int budget = ChromeBudget;
            var level = new List<(AutomationElement Element, ExtensionBrowser.UiNode Node)> { (element, root) };
            for (int depth = 0; depth < ChromeDepth && level.Count > 0; depth++)
            {
                var next = new List<(AutomationElement, ExtensionBrowser.UiNode)>();
                foreach (var (parent, node) in level)
                {
                    if (budget <= 0 || DateTime.UtcNow > deadline) return root;
                    AutomationElementCollection children;
                    try
                    {
                        using (cache.Activate()) children = parent.FindAll(TreeScope.Children, Condition.TrueCondition); // one call per element, properties included
                    }
                    catch (Exception x) when (ExtensionBrowser.IsAutomationFailure(x)) { continue; }
                    foreach (AutomationElement child in children)
                    {
                        if (budget-- <= 0) break;
                        var c = Describe(child, page: false);
                        node.Children.Add(c);
                        if (c.Type != "Document") next.Add((child, c)); // pages are read only by Page() and Text()
                    }
                }
                level = next;
            }
            return root;
        }
        catch (Exception e) when (ExtensionBrowser.IsAutomationFailure(e))
        {
            return null;
        }
    }

    /// <summary>The page's elements under its Document.</summary>
    public static ExtensionBrowser.UiNode? Page(ExtensionBrowser.UiNode document, DateTime deadline)
    {
        if (document.Native is not AutomationElement element || DateTime.UtcNow > deadline) return null;
        var cache = Request(TreeScope.Subtree, AutomationElementMode.None, page: true);
        AutomationElement tree;
        using (cache.Activate()) tree = element.GetUpdatedCache(cache);
        int budget = PageBudget;
        ExtensionBrowser.UiNode Convert(AutomationElement e, int depth)
        {
            var node = Describe(e, page: true);
            if (depth > 200) return node;
            foreach (AutomationElement child in e.CachedChildren)
            {
                if (budget-- <= 0) break;
                node.Children.Add(Convert(child, depth + 1));
            }
            return node;
        }
        var root = Convert(tree, 0);
        root.Name = document.Name.Length > 0 ? document.Name : root.Name;
        return root;
    }

    /// <summary>The browser's own text of the page, or null when its document has no TextPattern.</summary>
    public static string? Text(ExtensionBrowser.UiNode document)
    {
        if (document.Native is not AutomationElement element) return null;
        if (!element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) || pattern is not TextPattern text) return null;
        return text.DocumentRange.GetText(ExtensionBrowser.MaxContent);
    }
}
