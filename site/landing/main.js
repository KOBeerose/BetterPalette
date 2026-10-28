// BetterPalette landing page.
//
// The hero is a working palette: root search over apps and commands, answer
// cards (maths, percentages, currency, units, time zones, dates, colours,
// translation), bangs, path browsing, and the modes behind a keyword (cb, e,
// f, sn, ai). It runs entirely in the page and sends nothing anywhere. The
// rest of the page is a few small animations and the keycap section.

(() => {
  "use strict";

  const $ = (id) => document.getElementById(id);
  const root = document.documentElement;
  const isMac = () => root.dataset.platform === "mac";
  const reduced = matchMedia("(prefers-reduced-motion: reduce)").matches;
  const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

  // ------------------------------------------------------------ icons
  // 16×16 line icons, drawn with the stroke set in CSS.
  const I = {
    clipboard: '<path d="M5.5 3h-1A1.5 1.5 0 0 0 3 4.5v8A1.5 1.5 0 0 0 4.5 14h7a1.5 1.5 0 0 0 1.5-1.5v-8A1.5 1.5 0 0 0 11.5 3h-1M6 2h4v2H6zM5.5 7.5h5M5.5 10h3.5"/>',
    smile: '<circle cx="8" cy="8" r="6"/><path d="M5.8 9.6a3 3 0 0 0 4.4 0M6 6.4v.6M10 6.4v.6"/>',
    brand: '<path d="M8 1.8 13.4 5v6L8 14.2 2.6 11V5z"/>',
    gear: '<circle cx="8" cy="8" r="2.4"/><path d="M8 1.5v2M8 12.5v2M1.5 8h2M12.5 8h2M3.4 3.4l1.4 1.4M11.2 11.2l1.4 1.4M3.4 12.6l1.4-1.4M11.2 4.8l1.4-1.4"/>',
    findfile: '<path d="M7.5 14.2H4a1 1 0 0 1-1-1V2.8a1 1 0 0 1 1-1h5l3 3V7.5M9 1.8V5h3"/><circle cx="10.5" cy="11" r="2"/><path d="m12 12.5 1.8 1.8"/>',
    cmd: '<path d="M13 8a5 5 0 1 1-1.5-3.5M13 2.5V5h-2.5"/>',
    translate: '<path d="M2 3.5h6M5 2v1.5M3.5 3.5c.5 2.5 2 4 4 5M7 3.5c-.5 2.5-2 4.5-4.5 5.5M8.5 14l2.75-6.5L14 14M9.5 12H13"/>',
    briefcase: '<rect x="2" y="5" width="12" height="8.5" rx="1.5"/><path d="M6 5V3.5h4V5M2 9h12"/>',
    folder: '<path d="M2 4.5A1.5 1.5 0 0 1 3.5 3h3L8 4.5h4.5A1.5 1.5 0 0 1 14 6v5.5a1.5 1.5 0 0 1-1.5 1.5h-9A1.5 1.5 0 0 1 2 11.5z"/>',
    file: '<path d="M4 1.8h5l3 3v8.4a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V2.8a1 1 0 0 1 1-1zM9 1.8V5h3"/>',
    text: '<path d="M3 4h10M3 7h10M3 10h7M3 13h4"/>',
    link: '<path d="m6.5 9.5 3-3M7 4.5l1-1a2.8 2.8 0 0 1 4 4l-1 1M9 11.5l-1 1a2.8 2.8 0 0 1-4-4l1-1"/>',
    globe: '<circle cx="8" cy="8" r="6"/><path d="M2 8h12M8 2c1.7 1.8 2.5 3.8 2.5 6S9.7 12.2 8 14C6.3 12.2 5.5 10.2 5.5 8S6.3 3.8 8 2z"/>',
    clock: '<circle cx="8" cy="8" r="6"/><path d="M8 4.5V8l2.3 1.5"/>',
    calendar: '<rect x="2" y="3" width="12" height="11" rx="1.8"/><path d="M2 6.5h12M5.5 1.8v2.4M10.5 1.8v2.4"/>',
    calc: '<rect x="3" y="1.8" width="10" height="12.4" rx="1.6"/><path d="M5.5 4.5h5M5.5 8h.01M8 8h.01M10.5 8h.01M5.5 10.8h.01M8 10.8h.01M10.5 10.8h.01"/>',
    image: '<rect x="2" y="3" width="12" height="10" rx="1.6"/><circle cx="6" cy="6.5" r="1.2"/><path d="m2.5 11.5 3.5-3 3 2.5 2-1.5 2.5 2"/>',
    qr: '<path d="M2.5 2.5h4v4h-4zM9.5 2.5h4v4h-4zM2.5 9.5h4v4h-4zM9.5 9.5H11M13.5 9.5V11M9.5 13.5h4M11.5 11.5v.01"/>',
    dropper: '<path d="m11 2 3 3-1.5 1.5-3-3zM9.5 5 3.5 11v1.5H5l6-6"/>',
    window: '<rect x="2" y="3" width="12" height="10" rx="1.6"/><path d="M2 6h12"/>',
    halves: '<rect x="2" y="3" width="12" height="10" rx="1.6"/><path d="M8 3v10"/>',
    cup: '<path d="M3 6h8v4a3 3 0 0 1-3 3H6a3 3 0 0 1-3-3zM11 7h1a1.5 1.5 0 0 1 0 3h-1M5.5 2.5V4M8.5 2.5V4"/>',
    lock: '<rect x="3.5" y="7" width="9" height="7" rx="1.5"/><path d="M5.5 7V5a2.5 2.5 0 0 1 5 0v2"/>',
    moon: '<path d="M13 9.6A5.2 5.2 0 0 1 6.4 3a5.2 5.2 0 1 0 6.6 6.6z"/>',
    keyboard: '<rect x="1.5" y="4" width="13" height="8.5" rx="1.5"/><path d="M4 7h.01M6.5 7h.01M9 7h.01M11.5 7h.01M5 10h6"/>',
    monitor: '<rect x="2" y="2.5" width="12" height="8.5" rx="1.5"/><path d="M5.5 14h5M8 11v3"/>',
    sparkle: '<path d="m8 2 1.3 3.7L13 7l-3.7 1.3L8 12l-1.3-3.7L3 7l3.7-1.3z"/>',
    quit: '<circle cx="8" cy="8" r="6"/><path d="m6 6 4 4m0-4-4 4"/>',
    grid: '<path d="M3 3h4v4H3zM9 3h4v4H9zM3 9h4v4H3zM9 9h4v4H9z"/>',
    terminal: '<rect x="1.8" y="2.5" width="12.4" height="11" rx="1.6"/><path d="m4.5 6 2 2-2 2M8 10.5h3.5"/>',
    speaker: '<path d="M2.5 6.5v3H5L8 12.5v-9L5 6.5zM10.5 6a2.8 2.8 0 0 1 0 4M12.5 4a5.5 5.5 0 0 1 0 8"/>',
    star: '<path d="m8 2 1.8 3.8 4.2.5-3.1 2.9.8 4.1L8 11.3l-3.7 2 .8-4.1L2 6.3l4.2-.5z"/>',
    mail: '<path d="M2 4h12v8.5H2zM2 4.5 8 9l6-4.5"/>',
    chat: '<path d="M2.5 7.5C2.5 4.7 5 3 8 3s5.5 1.7 5.5 4.5S11 12 8 12c-.8 0-1.5-.1-2.2-.3L3 13l.7-2.3c-.8-.9-1.2-2-1.2-3.2z"/>',
    note: '<path d="M6 12.5V4l7-1.5V11M6 12.5a1.8 1.8 0 1 1-1.8-1.8A1.8 1.8 0 0 1 6 12.5zM13 11a1.8 1.8 0 1 1-1.8-1.8A1.8 1.8 0 0 1 13 11z"/>',
    chart: '<path d="M2 12.5h12M4 10l2.5-3 2.5 2 3.5-5"/>',
    map: '<path d="m2 4 4-1.5L10 4l4-1.5V12l-4 1.5L6 12l-4 1.5zM6 2.5V12M10 4v9.5"/>',
    check: '<path d="m3 8.5 3 3 7-7"/>',
    code: '<path d="M10.5 3.5 14 8l-3.5 4.5M5.5 3.5 2 8l3.5 4.5"/>',
    hammer: '<path d="M9 3.5 12.5 7M3 13l6.5-6.5M8.5 2.5l3-1 3 3-1 3"/>',
    bag: '<path d="M3 5.5h10l-.8 8H3.8zM5.5 5.5V4a2.5 2.5 0 0 1 5 0v1.5"/>',
    scissors: '<path d="m5 5.5 8 7.5M5 10.5 13 3"/><circle cx="4" cy="4" r="1.5"/><circle cx="4" cy="12" r="1.5"/>',
    brush: '<path d="M13.5 2.5 7 9M7 9c-1.5-.5-3 .5-3 2 0 1.2-.8 2-2 2 1 .8 2.2 1 3.5 1 2 0 3-1.5 2.5-3.5z"/>',
  };
  const svg = (name) => `<svg viewBox="0 0 16 16" aria-hidden="true">${I[name]}</svg>`;
  const logo = (name) => `<span class="app-ic"><img src="/assets/apps/${name}.svg" alt="" width="16" height="16" /></span>`;
  const glyph = (name, bg) => `<span class="app-ic g" style="background:${bg}">${svg(name)}</span>`;
  const swatch = (css) => `<span class="sw" style="background:${css}"></span>`;

  // Keycaps for the palette's own pills. Tokens: mod, shift, alt, ctrl, enter, tab, esc, a letter.
  function keys(spec) {
    const mac = isMac();
    const name = {
      mod: mac ? "⌘" : "Ctrl", shift: mac ? "⇧" : "Shift", alt: mac ? "⌥" : "Alt", ctrl: mac ? "⌃" : "Ctrl",
      enter: "↵", tab: mac ? "⇥" : "Tab", esc: "Esc", space: "Space", up: "↑", down: "↓",
    };
    return spec.split("+").map((t) => `<kbd class="k">${esc(name[t] || t.toUpperCase())}</kbd>`).join("");
  }

  // ------------------------------------------------------------- data
  const g = (a, b) => `linear-gradient(160deg,${a},${b})`;
  const APPS = {
    mac: [
      ["Safari", logo("safari")], ["Finder", glyph("smile", g("#6cc8ff", "#1d6ff2"))], ["Notes", glyph("text", g("#ffd95a", "#f5b400"))],
      ["Mail", glyph("mail", g("#5cb8ff", "#1a73f0"))], ["Calendar", glyph("calendar", g("#ff6b6b", "#e5322d"))],
      ["Messages", glyph("chat", g("#6ee26a", "#24b93c"))], ["Music", glyph("note", g("#ff6c87", "#f2284d"))],
      ["Photos", glyph("image", g("#ffb347", "#c051ff"))], ["Terminal", glyph("terminal", g("#3a3a3c", "#111"))],
      ["System Settings", glyph("gear", g("#a0a0a6", "#5a5a60"))], ["Xcode", glyph("hammer", g("#5fb4ff", "#1460d9"))],
      ["Preview", glyph("image", g("#7cc4ff", "#2f7de0"))], ["Activity Monitor", glyph("chart", g("#3a3a3c", "#111"))],
      ["App Store", glyph("grid", g("#4fb3ff", "#1263f0"))], ["Calculator", glyph("calc", g("#ff9f0a", "#ea6c00"))],
      ["Maps", glyph("map", g("#7bdc6d", "#2fa84f"))], ["Reminders", glyph("check", g("#ffffff", "#9aa0a6"))],
      ["TextEdit", glyph("text", g("#b9b9bf", "#6e6e74"))], ["Visual Studio Code", glyph("code", g("#3ea6ff", "#0065a9"))],
    ],
    windows: [
      ["File Explorer", glyph("folder", g("#ffd666", "#f0a800"))], ["Microsoft Edge", glyph("globe", g("#36d1a3", "#0f78d4"))],
      ["Outlook", logo("outlook")], ["Notepad", glyph("text", g("#7cc4ff", "#2f7de0"))],
      ["Terminal", glyph("terminal", g("#3a3a3c", "#111"))], ["Settings", glyph("gear", g("#a0a0a6", "#5a5a60"))],
      ["Task Manager", glyph("chart", g("#5ddc8a", "#13894a"))], ["Paint", glyph("brush", g("#ffb347", "#e5582d"))],
      ["Photos", glyph("image", g("#6cc8ff", "#7a4dff"))], ["Calculator", glyph("calc", g("#5a5a60", "#2a2a2e"))],
      ["Microsoft Store", glyph("bag", g("#4fb3ff", "#1263f0"))], ["Snipping Tool", glyph("scissors", g("#ff6c87", "#c2185b"))],
      ["Visual Studio Code", glyph("code", g("#3ea6ff", "#0065a9"))], ["Safari", null],
    ],
    both: [
      ["Slack", logo("slack")], ["Notion", logo("notion")], ["Figma", logo("figma")], ["Google Chrome", logo("googlechrome")],
      ["Arc", logo("arc")], ["Cursor", logo("cursor")], ["Discord", logo("discord")], ["Linear", logo("linear")],
      ["Zoom", logo("zoom")], ["Obsidian", logo("obsidian")], ["Todoist", logo("todoist")], ["WhatsApp", logo("whatsapp")],
      ["Telegram", logo("telegram")], ["Firefox", logo("firefox")], ["Claude", logo("claude")],
    ],
  };

  // Built-in commands. mode: what ⇥ opens. only: one platform.
  const COMMANDS = [
    { title: "Clipboard History", icon: "clipboard", mode: "clip", kw: "cb" },
    { title: "Search Emoji", icon: "smile", mode: "emoji", kw: "e" },
    { title: "Search Brand Icons", icon: "brand", toast: "Brand Icons opens: every logo, as SVG or PNG" },
    { title: "Search Files", sub: "BetterPalette", icon: "findfile", mode: "files", kw: "f" },
    { title: "Search Snippets", sub: "BetterPalette", icon: "text", mode: "snip", kw: "sn" },
    { title: "Ask AI", sub: "AI", icon: "sparkle", mode: "ai", kw: "ai" },
    { title: "Search Fonts", sub: "BetterPalette", icon: "cmd", open: true },
    { title: "Search Screenshots", sub: "BetterPalette · by text in them", icon: "cmd", open: true },
    { title: "Switch Windows", sub: "BetterPalette · every window of every app", icon: "window", open: true },
    { title: "Caffeinate", sub: "BetterPalette · keep awake", icon: "cup", toast: "Caffeinated: it stays awake until you say" },
    { title: "Copy Text from Screen", sub: "OCR", icon: "image", toast: "Drag out an area, and its text is copied" },
    { title: "Scan QR Code on Screen", sub: "BetterPalette", icon: "qr", only: "mac", toast: "Drag over a QR code to read it" },
    { title: "Pick Color", sub: "BetterPalette", icon: "dropper", toast: "Click anywhere on screen to copy its colour" },
    { title: "Left Half", sub: "Window", icon: "halves", toast: "The front window now fills the left half" },
    { title: "Maximize", sub: "Window", icon: "window", toast: "The front window now fills the screen" },
    { title: "Quit All Applications", sub: "BetterPalette", icon: "quit", toast: "Everything quits, after asking" },
    { title: "Quit All Except Frontmost", sub: "BetterPalette", icon: "quit", toast: "Everything but the front app quits" },
    { title: "Lock Screen", sub: "System", icon: "lock", toast: "The screen locks" },
    { title: "Toggle Dark Mode", sub: "System", icon: "moon", toast: "The system switches between light and dark" },
    { title: "Change Display Resolution", sub: "BetterPalette", icon: "monitor", open: true },
    { title: "Running Apps", sub: "BetterPalette · CPU and memory", icon: "chart", open: true },
    { title: "My Schedule", sub: "BetterPalette · join meetings", icon: "calendar", only: "mac", open: true },
    { title: "Keyboard Shortcuts", sub: "BetterPalette", icon: "keyboard", open: true },
    { title: "Translate to French", sub: "AI · selected text", icon: "translate", toast: "Select text in any app, and the French streams in" },
    { title: "Make More Professional", sub: "AI · selected text", icon: "briefcase", toast: "Select text in any app, and ⇧↵ replaces it" },
    { title: "Fix Spelling and Grammar", sub: "AI · selected text", icon: "check", toast: "Select text in any app, and ⇧↵ replaces it" },
    { title: "Summarize", sub: "AI · selected text", icon: "text", toast: "Select text in any app, and the summary streams in" },
    { title: "Volume Up", sub: "System", icon: "speaker", toast: "Louder" },
    { title: "BetterPalette Settings", icon: "gear", toast: "Settings opens" },
  ];

  const BANGS = {
    yt: ["YouTube", "youtube.com"], g: ["Google", "google.com"], w: ["Wikipedia", "wikipedia.org"], gh: ["GitHub", "github.com", "github"],
    maps: ["Google Maps", "maps.google.com"], a: ["Amazon", "amazon.com"], r: ["Reddit", "reddit.com"], npm: ["npm", "npmjs.com"],
    mdn: ["MDN Web Docs", "developer.mozilla.org"], imdb: ["IMDb", "imdb.com"], so: ["Stack Overflow", "stackoverflow.com"],
    ddg: ["DuckDuckGo", "duckduckgo.com"], wa: ["Wolfram|Alpha", "wolframalpha.com"], crates: ["crates.io", "crates.io"],
    hn: ["Hacker News", "news.ycombinator.com"], claude: ["Claude", "claude.ai", "claude"], figma: ["Figma", "figma.com", "figma"],
    notion: ["Notion", "notion.so", "notion"], wiki: ["Wikipedia", "wikipedia.org"], tr: ["Google Translate", "translate.google.com"],
  };

  // ECB-style rates per euro. Fixed for the demo; the app fetches the day's file.
  const RATES = { EUR: 1, USD: 1.1655, CAD: 1.6604, GBP: 0.8721, JPY: 172.4, CHF: 0.934, MAD: 10.62, CNY: 8.32, INR: 103.2, AUD: 1.77, SEK: 11.02, NOK: 11.71, MXN: 21.6, BRL: 6.22, KRW: 1622, TRY: 48.4 };
  const CURNAME = { EUR: "Euro", USD: "US Dollar", CAD: "Canadian Dollar", GBP: "British Pound", JPY: "Japanese Yen", CHF: "Swiss Franc", MAD: "Moroccan Dirham", CNY: "Chinese Yuan", INR: "Indian Rupee", AUD: "Australian Dollar", SEK: "Swedish Krona", NOK: "Norwegian Krone", MXN: "Mexican Peso", BRL: "Brazilian Real", KRW: "South Korean Won", TRY: "Turkish Lira" };
  const CURSYM = { "$": "USD", "€": "EUR", "£": "GBP", "¥": "JPY" };
  const CURWORD = { dollar: "USD", dollars: "USD", euro: "EUR", euros: "EUR", pound: "GBP", pounds: "GBP", yen: "JPY", dirham: "MAD", dirhams: "MAD" };

  // [factor to base, category, label]; temperatures are special-cased.
  const UNITS = {
    mm: [0.001, "len", "mm"], cm: [0.01, "len", "cm"], m: [1, "len", "m"], km: [1000, "len", "km"], in: [0.0254, "len", "in"], inch: [0.0254, "len", "in"], inches: [0.0254, "len", "in"],
    ft: [0.3048, "len", "ft"], feet: [0.3048, "len", "ft"], foot: [0.3048, "len", "ft"], yd: [0.9144, "len", "yd"], mi: [1609.344, "len", "mi"], mile: [1609.344, "len", "mi"], miles: [1609.344, "len", "mi"],
    g: [0.001, "mass", "g"], kg: [1, "mass", "kg"], lb: [0.45359237, "mass", "lb"], lbs: [0.45359237, "mass", "lb"], oz: [0.028349523, "mass", "oz"], st: [6.35029318, "mass", "st"],
    ml: [0.001, "vol", "ml"], l: [1, "vol", "L"], liter: [1, "vol", "L"], litre: [1, "vol", "L"], gal: [3.785411784, "vol", "gal"], cup: [0.2365882365, "vol", "cups"], cups: [0.2365882365, "vol", "cups"],
    kb: [1e3, "data", "KB"], mb: [1e6, "data", "MB"], gb: [1e9, "data", "GB"], tb: [1e12, "data", "TB"],
    kmh: [1, "speed", "km/h"], "km/h": [1, "speed", "km/h"], mph: [1.609344, "speed", "mph"],
    c: [0, "temp", "°C"], "°c": [0, "temp", "°C"], celsius: [0, "temp", "°C"], f: [0, "temp", "°F"], "°f": [0, "temp", "°F"], fahrenheit: [0, "temp", "°F"], k: [0, "temp", "K"], kelvin: [0, "temp", "K"],
  };
  const UNITDEFAULT = { km: "mi", mi: "km", m: "ft", ft: "m", cm: "in", in: "cm", kg: "lb", lb: "kg", g: "oz", oz: "g", c: "f", f: "c", l: "gal", gal: "l", mph: "km/h", "km/h": "mph", kmh: "mph", mb: "gb", gb: "mb" };

  const CITIES = {
    tokyo: "Asia/Tokyo", paris: "Europe/Paris", london: "Europe/London", "new york": "America/New_York", nyc: "America/New_York",
    "san francisco": "America/Los_Angeles", sf: "America/Los_Angeles", "los angeles": "America/Los_Angeles", la: "America/Los_Angeles",
    berlin: "Europe/Berlin", madrid: "Europe/Madrid", rome: "Europe/Rome", amsterdam: "Europe/Amsterdam", lisbon: "Europe/Lisbon",
    casablanca: "Africa/Casablanca", rabat: "Africa/Casablanca", montreal: "America/Toronto", toronto: "America/Toronto", vancouver: "America/Vancouver",
    chicago: "America/Chicago", "mexico city": "America/Mexico_City", "sao paulo": "America/Sao_Paulo", sydney: "Australia/Sydney",
    dubai: "Asia/Dubai", singapore: "Asia/Singapore", mumbai: "Asia/Kolkata", delhi: "Asia/Kolkata", beijing: "Asia/Shanghai",
    shanghai: "Asia/Shanghai", "hong kong": "Asia/Hong_Kong", seoul: "Asia/Seoul", moscow: "Europe/Moscow", istanbul: "Europe/Istanbul",
    cairo: "Africa/Cairo", lagos: "Africa/Lagos", nairobi: "Africa/Nairobi", auckland: "Pacific/Auckland", utc: "UTC",
  };

  const TRANSLATIONS = {
    hello: { french: "Bonjour", spanish: "Hola", german: "Hallo", italian: "Ciao", japanese: "こんにちは", arabic: "مرحبا", portuguese: "Olá", english: "Hello" },
    "thank you": { french: "Merci", spanish: "Gracias", german: "Danke", italian: "Grazie", japanese: "ありがとう", arabic: "شكرا", portuguese: "Obrigado", english: "Thank you" },
    "good morning": { french: "Bonjour", spanish: "Buenos días", german: "Guten Morgen", italian: "Buongiorno", japanese: "おはよう", arabic: "صباح الخير", portuguese: "Bom dia", english: "Good morning" },
    goodbye: { french: "Au revoir", spanish: "Adiós", german: "Auf Wiedersehen", italian: "Arrivederci", japanese: "さようなら", arabic: "مع السلامة", portuguese: "Adeus", english: "Goodbye" },
    merci: { english: "Thank you", spanish: "Gracias", german: "Danke" },
    bonjour: { english: "Hello", spanish: "Hola", german: "Hallo" },
    cheers: { french: "Santé", spanish: "Salud", german: "Prost", italian: "Salute", japanese: "乾杯" },
  };

  // Emoji: glyph and name, in groups. A few more words after "|" help search.
  const EMOJI = [
    ["Smileys & Emotion", "😀 grinning face|happy smile;😃 grinning face with big eyes|happy;😄 grinning face with smiling eyes|happy;😁 beaming face|grin;😆 grinning squinting face|laugh;😅 grinning face with sweat|relief;🤣 rolling on the floor laughing|lol;😂 face with tears of joy|lol laugh;🙂 slightly smiling face;🙃 upside-down face;🫠 melting face;😉 winking face;😊 smiling face with smiling eyes|blush;😇 smiling face with halo|angel;🥰 smiling face with hearts|love;😍 smiling face with heart-eyes|love;🤩 star-struck|wow;😘 face blowing a kiss|love;😋 face savoring food|yum;😎 smiling face with sunglasses|cool;🤓 nerd face|geek;🧐 face with monocle;🤔 thinking face|hmm;🫡 saluting face;🤫 shushing face|quiet;😐 neutral face;😴 sleeping face|tired zzz;🥳 partying face|party celebrate birthday;🤯 exploding head|mind blown;😭 loudly crying face|sad;😤 face with steam|angry;😱 face screaming in fear|scared;🥹 face holding back tears;🙄 face with rolling eyes;😬 grimacing face|awkward;🤗 smiling face with open hands|hug"],
    ["People & Body", "👍 thumbs up|yes ok like approve;👎 thumbs down|no dislike;👏 clapping hands|applause;🙌 raising hands|hooray celebrate;🙏 folded hands|please thanks pray;🤝 handshake|deal agree;👋 waving hand|hello hi bye;✌️ victory hand|peace;🤞 crossed fingers|luck;👌 OK hand|ok perfect;💪 flexed biceps|strong;🫶 heart hands|love;👀 eyes|look see;🧠 brain|smart think;🤷 person shrugging|shrug dunno;🙋 person raising hand|hi question"],
    ["Animals & Nature", "🐶 dog face|puppy;🐱 cat face|kitten;🦊 fox;🐼 panda;🐨 koala;🦁 lion;🐸 frog;🐙 octopus;🦄 unicorn;🐝 honeybee|bee;🌸 cherry blossom|flower spring;🌻 sunflower|flower;🌲 evergreen tree;🔥 fire|lit hot;⭐ star;🌈 rainbow;☀️ sun|weather;🌙 crescent moon|night;❄️ snowflake|cold winter;🌊 water wave|ocean sea"],
    ["Food & Drink", "☕ hot beverage|coffee tea;🍕 pizza;🍔 hamburger|burger;🌮 taco;🍣 sushi;🍜 steaming bowl|ramen noodles;🥐 croissant;🍩 doughnut|donut;🍪 cookie;🎂 birthday cake|party;🍰 shortcake|cake;🍎 red apple|fruit;🥑 avocado;🍷 wine glass;🍺 beer mug|cheers;🥂 clinking glasses|cheers celebrate party;🍾 bottle with popping cork|celebrate party champagne"],
    ["Activities & Objects", "🎉 party popper|party celebrate tada;🎊 confetti ball|party celebrate;🎈 balloon|party birthday;🎁 wrapped gift|present birthday;🪩 mirror ball|party disco dance;🏆 trophy|win;⚽ soccer ball|football;🎮 video game|controller;🎧 headphone|music;🎸 guitar|music;📷 camera|photo;💻 laptop|computer;⌨️ keyboard;🖱️ computer mouse;📱 mobile phone;💡 light bulb|idea;📌 pushpin|pin;📎 paperclip|attach;✏️ pencil|edit write;📅 calendar|date;🔒 locked|lock secure;🔑 key|password;🚀 rocket|launch ship;⏰ alarm clock|time"],
    ["Symbols", "❤️ red heart|love;🧡 orange heart;💛 yellow heart;💚 green heart;💙 blue heart;💜 purple heart;🖤 black heart;💯 hundred points|100 perfect;✅ check mark button|done yes;❌ cross mark|no wrong;⚠️ warning;❓ question mark;‼️ double exclamation mark;✨ sparkles|magic new;💤 zzz|sleep;➡️ right arrow;♻️ recycling symbol"],
  ].map(([group, s]) => ({ group, list: s.split(";").map((e) => { const [head, more = ""] = e.split("|"); const i = head.indexOf(" "); return { ch: head.slice(0, i), name: head.slice(i + 1), words: (head.slice(i + 1) + " " + more).toLowerCase() }; }) }));
  const RECENT = ["👍", "❤️", "😂", "🙏", "✅"];

  const CLIPS = () => [
    { type: "Text", title: "Can we move the review to Friday at 4?", app: "Slack", when: "2m" },
    { type: "Link", title: "https://github.com/raycast/extensions", app: isMac() ? "Safari" : "Microsoft Edge", when: "14m" },
    { type: "Color", title: "#A46BFF", app: "Figma", when: "1h" },
    { type: "Image", title: "Image 520×120", app: isMac() ? "Preview" : "Snipping Tool", when: "3h", text: "Invoice 4271 Rabat" },
    { type: "Text", title: "cargo build --release", app: isMac() ? "Terminal" : "Windows Terminal", when: "Yesterday" },
    { type: "File", title: "Q3 report.pdf", app: isMac() ? "Finder" : "File Explorer", when: "Yesterday" },
    { type: "Text", title: "¯\\_(ツ)_/¯", app: isMac() ? "Notes" : "Notepad", when: "Mon" },
  ];
  const CLIPFILTERS = ["All", "Text", "Link", "Image", "File", "Color"];

  const today = () => new Date().toLocaleDateString(undefined, { day: "numeric", month: "long", year: "numeric" });
  const SNIPPETS = () => [
    { kw: ";shrug", name: "Shrug", text: "¯\\_(ツ)_/¯" },
    { kw: ";date", name: "Today's date", text: today() },
    { kw: ";addr", name: "Address", text: "14 Mill Lane, Bristol BS1 4AB" },
    { kw: ";meet", name: "Meeting reply", text: "Does Thursday at 3 work for you?" },
    { kw: ";sig", name: "Signature", text: "Best,\nSam" },
    { kw: ";email", name: "Email", text: "sam@example.com" },
  ];

  const FILES = () => {
    const h = isMac() ? "~/" : "~\\";
    const j = (...p) => h + p.join(isMac() ? "/" : "\\");
    return [
      ["Q3 report.pdf", j("Documents")], ["Invoice 4271.png", j("Downloads")], ["roadmap.md", j("Projects", "BetterPalette")],
      ["Screenshot 2026-10-01 at 14.32.png", j("Desktop")], ["budget.xlsx", j("Documents", "Finance")], ["Resume.pdf", j("Documents")],
      ["notes.txt", j("Desktop")], ["main.rs", j("Projects", "BetterPalette", "core", "src")], ["Trip to Lisbon.key", j("Documents")],
    ];
  };
  const TREE = {
    "": ["Applications", "Desktop", "Documents", "Downloads", "Movies", "Music", "Pictures", "Projects"],
    Projects: ["BetterPalette", "bang", "dotfiles", "website"],
    Documents: ["Finance", "Q3 report.pdf", "Resume.pdf", "Trip to Lisbon.key"],
    Downloads: ["Invoice 4271.png", "Installer.dmg"],
    Desktop: ["notes.txt", "Screenshot 2026-10-01 at 14.32.png"],
    "Projects/BetterPalette": ["core", "macos", "windows", "docs", "README.md", "ROADMAP.md"],
  };

  // ---------------------------------------------------------- matching
  // Prefix of the whole name, then a word start, then initials (vsc), then a
  // substring, then letters in order. Higher is better; 0 is no match.
  function score(name, q) {
    const n = name.toLowerCase();
    if (!q) return 1;
    if (n.startsWith(q)) return 100 - n.length / 100;
    const words = n.split(/[\s\-·.]+/);
    if (words.some((w) => w.startsWith(q))) return 80 - n.length / 100;
    const initials = words.map((w) => w[0]).join("");
    if (initials.startsWith(q.replace(/\s+/g, ""))) return 70;
    if (n.includes(q)) return 50;
    let i = 0;
    for (const ch of n) if (ch === q[i]) i++;
    return i === q.length && q.length > 1 ? 20 : 0;
  }

  // ----------------------------------------------------------- answers
  const fmt = (n, d = 8) => {
    if (!isFinite(n)) return "∞";
    const a = Math.abs(n);
    if (a !== 0 && (a >= 1e15 || a < 1e-6)) return n.toExponential(4).replace("e+", "e");
    return n.toLocaleString("en-US", { maximumFractionDigits: d });
  };

  // Maths: a small Pratt parser. "%" after a number is a percent; a percent
  // on the right of + or − is a share of the left (399 + 13%).
  function evalMath(src) {
    const toks = src.replace(/×/g, "*").replace(/÷/g, "/").replace(/,/g, "").match(/\d*\.?\d+(?:e[+-]?\d+)?|[a-z]+|\*\*|[-+*/^%()]|\S/gi);
    if (!toks) return null;
    let i = 0;
    const FN = { sqrt: Math.sqrt, sin: Math.sin, cos: Math.cos, tan: Math.tan, ln: Math.log, log: Math.log10, abs: Math.abs, round: Math.round, floor: Math.floor, ceil: Math.ceil };
    const CONST = { pi: Math.PI, e: Math.E };
    const peek = () => toks[i];
    const BP = { "+": 10, "-": 10, "*": 20, "/": 20, "^": 30, "**": 30 };
    function prefix() {
      const t = toks[i++];
      if (t === undefined) throw 0;
      if (t === "-") return { v: -expr(25).v };
      if (t === "+") return expr(25);
      if (t === "(") { const r = expr(0); if (toks[i++] !== ")") throw 0; return r; }
      if (/^\d|^\./.test(t)) return { v: parseFloat(t) };
      const l = t.toLowerCase();
      if (l in CONST) return { v: CONST[l] };
      if (l in FN) { const a = prefix(); return { v: FN[l](a.v) }; }
      throw 0;
    }
    function expr(rbp) {
      let left = prefix();
      for (;;) {
        let t = peek();
        if (t === "%") { i++; left = { v: left.v / 100, pct: true }; continue; }
        if (t === "(") t = "*"; // 2(3+4)
        const bp = BP[t];
        if (!bp || bp <= rbp) return left;
        if (peek() !== "(") i++;
        const right = expr(t === "^" || t === "**" ? bp - 1 : bp);
        if ((t === "+" || t === "-") && right.pct) left = { v: left.v * (1 + (t === "+" ? right.v : -right.v)) };
        else if (t === "+") left = { v: left.v + right.v };
        else if (t === "-") left = { v: left.v - right.v };
        else if (t === "*") left = { v: left.v * right.v };
        else if (t === "/") left = { v: left.v / right.v };
        else left = { v: Math.pow(left.v, right.v) };
      }
    }
    try {
      const r = expr(0);
      if (i !== toks.length || Number.isNaN(r.v)) return null;
      return r.v;
    } catch { return null; }
  }

  const card = (l, lt, r, rt, extra = {}) => ({ kind: "card", left: [l, lt], right: [r, rt], ...extra });
  const copyCard = (l, lt, r, rt, value) => card(l, lt, r, rt, { title: value, primary: `Copy ${value}`, copy: value, actions: answerActions(value) });
  function answerActions(v) {
    return [
      { title: "Copy Answer", keys: "enter", copy: v },
      { title: "Paste into Front App", keys: "shift+enter", toast: `${v} goes into the app you were in` },
      { title: "Copy as Plain Number", keys: "mod+shift+c", copy: v.replace(/[^\d.\-]/g, "") },
      { title: "Ask AI About This", keys: "tab", toast: "Ask AI opens with this answer" },
    ];
  }

  function percentAnswer(q) {
    let m = q.match(/^(-?[\d.,]+)\s*%\s*of\s+(.+)$/i);
    if (m) { const p = parseFloat(m[1]), base = evalMath(m[2]); if (base == null) return null; const v = (p / 100) * base; return copyCard(`${fmt(p)}% of ${fmt(base)}`, "Percentage", fmt(v), "Result", fmt(v)); }
    m = q.match(/^(-?[\d.,]+)\s*%\s*off\s+(.+)$/i);
    if (m) { const p = parseFloat(m[1]), base = evalMath(m[2]); if (base == null) return null; const v = base * (1 - p / 100); return copyCard(`${fmt(base)} − ${fmt(p)}%`, "Discount", fmt(v, 2), `You save ${fmt(base - v, 2)}`, fmt(v, 2)); }
    return null;
  }

  function mathAnswer(q) {
    if (!/[-+*/^×÷%()]|\b(sqrt|sin|cos|tan|ln|log|abs|pi)\b/i.test(q)) return null;
    if (!/\d|pi/i.test(q) || /[a-z]{2,}/i.test(q.replace(/\b(sqrt|sin|cos|tan|ln|log|abs|round|floor|ceil|pi)\b/gi, ""))) return null;
    const v = evalMath(q);
    if (v == null || Number.isNaN(v)) return null;
    return copyCard(q.replace(/\*/g, "×").replace(/\//g, "÷"), "Expression", fmt(v), Number.isInteger(v) && Math.abs(v) < 1e6 ? words(v) : "Result", fmt(v));
  }

  // 14 -> "Fourteen", for the tag under whole answers, as Raycast does.
  function words(n) {
    const a = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    const t = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
    const w = (x) => x < 20 ? a[x] : x < 100 ? t[Math.floor(x / 10)] + (x % 10 ? "-" + a[x % 10] : "") :
      x < 1000 ? a[Math.floor(x / 100)] + " hundred" + (x % 100 ? " " + w(x % 100) : "") :
      w(Math.floor(x / 1000)) + " thousand" + (x % 1000 ? " " + w(x % 1000) : "");
    const s = (n < 0 ? "minus " : "") + w(Math.abs(n));
    return s[0].toUpperCase() + s.slice(1);
  }

  function currencyAnswer(q) {
    const m = q.match(/^([$€£¥])?\s*(\d[\d,]*(?:\.\d+)?)\s*([a-z]{3}|[$€£¥]|dollars?|euros?|pounds?|yen|dirhams?)?(?:\s+(?:to|in|as|=|→)\s+([a-z]{3}|[$€£¥]|dollars?|euros?|pounds?|yen|dirhams?))?$/i);
    if (!m) return null;
    const code = (s) => !s ? null : CURSYM[s] || CURWORD[s.toLowerCase()] || (RATES[s.toUpperCase()] ? s.toUpperCase() : undefined);
    const from = code(m[1]) || code(m[3]);
    if (!from || (m[3] && !code(m[3])) || (m[4] && !code(m[4]))) return null;
    const to = code(m[4]) || (from === "CAD" ? "USD" : "CAD");
    const amt = parseFloat(m[2].replace(/,/g, ""));
    const v = (amt / RATES[from]) * RATES[to];
    const r = v.toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    return copyCard(`${fmt(amt, 2)} ${from}`, CURNAME[from], `${r} ${to}`, `${CURNAME[to]} · ECB sample rate`, `${r} ${to}`);
  }

  function unitAnswer(q) {
    const m = q.toLowerCase().match(/^(-?\d[\d,]*(?:\.\d+)?)\s*(°?[a-z/]+)(?:\s+(?:to|in|as|→)\s+(°?[a-z/]+))?$/);
    if (!m) return null;
    const from = UNITS[m[2]];
    const toKey = m[3] || UNITDEFAULT[m[2].replace("°", "")];
    const to = toKey && UNITS[toKey];
    if (!from || !to || from[1] !== to[1]) return null;
    const x = parseFloat(m[1].replace(/,/g, ""));
    let v;
    if (from[1] === "temp") {
      const c = from[2] === "°C" ? x : from[2] === "°F" ? (x - 32) * 5 / 9 : x - 273.15;
      v = to[2] === "°C" ? c : to[2] === "°F" ? c * 9 / 5 + 32 : c + 273.15;
    } else v = (x * from[0]) / to[0];
    const r = `${fmt(v, Math.abs(v) < 10 ? 4 : 2)} ${to[2]}`;
    return copyCard(`${fmt(x)} ${from[2]}`, UNITNAME[from[2]], r, UNITNAME[to[2]], r);
  }
  const UNITNAME = { mm: "Millimetres", cm: "Centimetres", m: "Metres", km: "Kilometres", in: "Inches", ft: "Feet", yd: "Yards", mi: "Miles", g: "Grams", kg: "Kilograms", lb: "Pounds", oz: "Ounces", st: "Stone", ml: "Millilitres", L: "Litres", gal: "US gallons", cups: "Cups", KB: "Kilobytes", MB: "Megabytes", GB: "Gigabytes", TB: "Terabytes", "km/h": "Kilometres an hour", mph: "Miles an hour", "°C": "Celsius", "°F": "Fahrenheit", K: "Kelvin" };

  // Time zones
  const offsetMin = (tz, d = new Date()) => {
    const p = (z) => new Date(d.toLocaleString("en-US", { timeZone: z }));
    return Math.round((p(tz) - p("UTC")) / 60000);
  };
  const timeIn = (tz, d = new Date()) => d.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit", timeZone: tz });
  const dayIn = (tz, d = new Date()) => d.toLocaleDateString(undefined, { weekday: "short", timeZone: tz });
  const cityName = (c) => c.replace(/\b\w/g, (x) => x.toUpperCase()).replace(/^(Nyc|Sf|La|Utc)$/, (x) => x.toUpperCase());
  const hereTz = Intl.DateTimeFormat().resolvedOptions().timeZone;
  const diffLabel = (a, b) => {
    const h = (offsetMin(b) - offsetMin(a)) / 60;
    return h === 0 ? "Same time" : `${h > 0 ? "+" : "−"}${Math.abs(h)} h`;
  };
  const cityRe = Object.keys(CITIES).sort((a, b) => b.length - a.length).join("|");

  function timeAnswer(q) {
    q = q.toLowerCase().trim();
    let m = q.match(new RegExp(`^(?:time|now|what time is it)\\s+(?:in|at)\\s+(${cityRe})$`)) || q.match(new RegExp(`^(${cityRe})\\s+time$`));
    if (m) {
      const tz = CITIES[m[1]];
      const t = timeIn(tz);
      return copyCard(timeIn(hereTz), `Here · ${dayIn(hereTz)}`, t, `${cityName(m[1])} · ${dayIn(tz)} · ${diffLabel(hereTz, tz)}`, t);
    }
    m = q.match(new RegExp(`^(?:diff\\s+)?(${cityRe})\\s+(?:vs\\.?|and|to)?\\s*(${cityRe})$`));
    if (m && m[1] !== m[2]) {
      const a = CITIES[m[1]], b = CITIES[m[2]];
      return copyCard(timeIn(a), `${cityName(m[1])} · ${dayIn(a)}`, timeIn(b), `${cityName(m[2])} · ${diffLabel(a, b)}`, timeIn(b));
    }
    m = q.match(new RegExp(`^(\\d{1,2})(?::(\\d{2}))?\\s*(am|pm)?\\s+(${cityRe})\\s+(?:in|to)\\s+(${cityRe})$`));
    if (m) {
      const r = convertWall(+m[1], +(m[2] || 0), m[3], CITIES[m[4]], CITIES[m[5]]);
      return copyCard(r.from, `${cityName(m[4])}`, r.to, `${cityName(m[5])}${r.dayShift}`, r.to);
    }
    return null;
  }
  // A wall-clock time in one zone, shown in another, today.
  function convertWall(h, min, ampm, fromTz, toTz) {
    if (ampm === "pm" && h < 12) h += 12;
    if (ampm === "am" && h === 12) h = 0;
    const now = new Date();
    const utcMs = Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate(), h, min) - offsetMin(fromTz, now) * 60000;
    const d = new Date(utcMs);
    const fromDay = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate(), h, min));
    const dd = (z, x) => x.toLocaleDateString("en-CA", { timeZone: z });
    const shift = dd(toTz, d) > dd("UTC", fromDay) ? " · next day" : dd(toTz, d) < dd("UTC", fromDay) ? " · day before" : "";
    const from = fromDay.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit", timeZone: "UTC" });
    return { from, to: timeIn(toTz, d), dayShift: shift };
  }

  // Dates
  const MONTHS = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];
  const DAYS = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];
  const startOfDay = (d) => new Date(d.getFullYear(), d.getMonth(), d.getDate());
  const longDate = (d) => d.toLocaleDateString(undefined, { weekday: "short", day: "numeric", month: "long", year: "numeric" });
  function parseDate(s) {
    s = s.trim().toLowerCase();
    const now = startOfDay(new Date());
    if (s === "today") return now;
    if (s === "tomorrow") return new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1);
    if (s === "christmas" || s === "xmas") s = "25 dec";
    if (s === "new year" || s === "new year's day") s = "1 jan";
    let m = s.match(/^(\d{4})-(\d{1,2})-(\d{1,2})$/);
    if (m) return new Date(+m[1], +m[2] - 1, +m[3]);
    m = s.match(/^(\d{1,2})(?:st|nd|rd|th)?\s+([a-z]{3})[a-z]*(?:\s+(\d{4}))?$/) || s.match(/^([a-z]{3})[a-z]*\s+(\d{1,2})(?:st|nd|rd|th)?(?:,?\s+(\d{4}))?$/);
    if (m) {
      let [day, mon] = /^\d/.test(m[1]) ? [+m[1], m[2]] : [+m[2], m[1]];
      const mi = MONTHS.indexOf(mon);
      if (mi < 0) return null;
      return { day, mi, year: m[3] ? +m[3] : null };
    }
    const di = DAYS.findIndex((d) => d.startsWith(s) && s.length >= 3);
    if (di >= 0) { const d = new Date(now); d.setDate(d.getDate() + (((di - d.getDay() + 7) % 7) || 7)); return d; }
    return null;
  }
  function resolve(p, future) {
    if (!p || p instanceof Date) return p;
    const now = startOfDay(new Date());
    let d = new Date(p.year ?? now.getFullYear(), p.mi, p.day);
    if (p.year == null && future && d < now) d = new Date(now.getFullYear() + 1, p.mi, p.day);
    if (p.year == null && !future && d > now) d = new Date(now.getFullYear() - 1, p.mi, p.day);
    return d;
  }
  const UNITDAYS = { day: 1, days: 1, week: 7, weeks: 7, month: 30, months: 30 };
  function dateAnswer(q) {
    q = q.toLowerCase().trim();
    const now = startOfDay(new Date());
    const span = (n) => `${fmt(n)} day${Math.abs(n) === 1 ? "" : "s"}`;
    let m = q.match(/^days?\s+(until|till|to|since)\s+(.+)$/);
    if (m) {
      const d = resolve(parseDate(m[2]), m[1] !== "since");
      if (!d) return null;
      const n = Math.round((d - now) / 864e5) * (m[1] === "since" ? -1 : 1);
      return copyCard(longDate(d), m[1] === "since" ? "Since" : "Until", span(n), weeksOf(n), span(n));
    }
    m = q.match(/^in\s+(\d+)\s+(days?|weeks?|months?)$/) || q.match(/^(\d+)\s+(days?|weeks?|months?)\s+(ago|from now)$/);
    if (m) {
      const n = +m[1], sign = m[3] === "ago" ? -1 : 1;
      const d = new Date(now);
      if (m[2].startsWith("month")) d.setMonth(d.getMonth() + sign * n); else d.setDate(d.getDate() + sign * n * UNITDAYS[m[2]]);
      return copyCard(q.replace(/^in /, "In "), "From today", longDate(d), relWeeks(d, now), longDate(d));
    }
    m = q.match(/^(.+?)\s*([+-])\s*(\d+)\s+(days?|weeks?)$/);
    if (m) {
      const base = resolve(parseDate(m[1]), true);
      if (!base) return null;
      const d = new Date(base); d.setDate(d.getDate() + (m[2] === "-" ? -1 : 1) * +m[3] * UNITDAYS[m[4]]);
      return copyCard(longDate(base), `${m[2]} ${m[3]} ${m[4]}`, longDate(d), relWeeks(d, now), longDate(d));
    }
    return null;
  }
  const weeksOf = (n) => (Math.abs(n) >= 14 ? `${fmt(Math.floor(Math.abs(n) / 7))} weeks and ${Math.abs(n) % 7} days` : "Days");
  const relWeeks = (d, now) => { const n = Math.round((d - now) / 864e5); return n === 0 ? "Today" : `${span2(n)} ${n > 0 ? "from now" : "ago"}`; };
  const span2 = (n) => `${fmt(Math.abs(n))} day${Math.abs(n) === 1 ? "" : "s"}`;

  // Colours: rows for each format, as the app shows them.
  function colorRows(q) {
    let rgb = null, m;
    const s = q.trim().toLowerCase();
    if ((m = s.match(/^#?([0-9a-f]{3}|[0-9a-f]{6})$/)) && (s.startsWith("#") || /[a-f]/.test(m[1]) && m[1].length === 6)) {
      let h = m[1]; if (h.length === 3) h = h.replace(/./g, "$&$&");
      rgb = [0, 2, 4].map((i) => parseInt(h.slice(i, i + 2), 16));
    } else if ((m = s.match(/^rgba?\(?\s*(\d{1,3})[\s,]+(\d{1,3})[\s,]+(\d{1,3})\s*\)?$/))) {
      rgb = [m[1], m[2], m[3]].map((x) => Math.min(255, +x));
    } else if ((m = s.match(/^hsla?\(?\s*(\d{1,3}(?:\.\d+)?)[\s,]+(\d{1,3}(?:\.\d+)?)%?[\s,]+(\d{1,3}(?:\.\d+)?)%?\s*\)?$/))) {
      rgb = hslToRgb(+m[1], +m[2] / 100, +m[3] / 100);
    }
    if (!rgb) return null;
    const hex = "#" + rgb.map((x) => x.toString(16).padStart(2, "0")).join("").toUpperCase();
    const [h, sl, l] = rgbToHsl(...rgb);
    const f = rgb.map((x) => (x / 255).toFixed(3));
    const rows = [
      [hex, "HEX"], [`rgb(${rgb.join(", ")})`, "RGB"], [`hsl(${h}, ${sl}%, ${l}%)`, "HSL"],
      [`Color(red: ${f[0]}, green: ${f[1]}, blue: ${f[2]})`, "SwiftUI"],
      isMac() ? [`NSColor(srgbRed: ${f[0]}, green: ${f[1]}, blue: ${f[2]}, alpha: 1.000)`, "AppKit"] : [`Color.FromRgb(${rgb.join(", ")})`, "WPF"],
      [`--color: ${hex};`, "CSS variable"],
    ];
    return rows.map(([t, s]) => ({ icon: swatch(hex), title: t, sub: s, primary: `Copy ${t.length > 22 ? s : t}`, copy: t, actions: answerActions(t) }));
  }
  function hslToRgb(h, s, l) {
    const k = (n) => (n + h / 30) % 12, a = s * Math.min(l, 1 - l);
    const f = (n) => l - a * Math.max(-1, Math.min(k(n) - 3, Math.min(9 - k(n), 1)));
    return [f(0), f(8), f(4)].map((x) => Math.round(x * 255));
  }
  function rgbToHsl(r, g, b) {
    r /= 255; g /= 255; b /= 255;
    const mx = Math.max(r, g, b), mn = Math.min(r, g, b), l = (mx + mn) / 2;
    let h = 0, s = 0;
    if (mx !== mn) {
      const d = mx - mn;
      s = l > 0.5 ? d / (2 - mx - mn) : d / (mx + mn);
      h = mx === r ? (g - b) / d + (g < b ? 6 : 0) : mx === g ? (b - r) / d + 2 : (r - g) / d + 4;
      h *= 60;
    }
    return [Math.round(h), Math.round(s * 100), Math.round(l * 100)];
  }

  function translateAnswer(q) {
    const m = q.toLowerCase().match(/^(?:translate\s+)?(.+?)\s+(?:in|to|into)\s+(french|spanish|german|italian|japanese|arabic|portuguese|english)$/);
    if (!m) return null;
    const src = m[1].replace(/^["“]|["”]$/g, "");
    const lang = m[2][0].toUpperCase() + m[2].slice(1);
    const t = TRANSLATIONS[src]?.[m[2]];
    if (t) return copyCard(src[0].toUpperCase() + src.slice(1), src === "merci" || src === "bonjour" ? "French" : "English", t, `${lang} · on-device`, t);
    return { kind: "row", icon: svg("translate"), title: `Translate “${src}” to ${lang}`, sub: "AI", acc: "Command", toast: "Your AI provider translates the words this page doesn't know" };
  }

  // Bangs: "!yt lofi" or "lofi yt!"
  function bangRows(q) {
    let m = q.match(/^!(\w+)(?:\s+(.*))?$/) || q.match(/^(.+?)\s+(\w+)!$/);
    if (!m) return null;
    const [key, text] = q.startsWith("!") ? [m[1], m[2] || ""] : [m[2], m[1]];
    const icon = (b) => (b[2] ? logo(b[2]) : svg("globe"));
    if (BANGS[key.toLowerCase()] && text) {
      const b = BANGS[key.toLowerCase()];
      return [{ icon: icon(b), title: `Search ${b[0]} for “${text}”`, sub: `!${key.toLowerCase()} · ${b[1]}`, acc: "Bang", primary: `Search ${b[0]}`, toast: `${b[1]} opens with “${text}”`, actions: webActions(b[1]) }];
    }
    if (q.startsWith("!") && !text) {
      return Object.entries(BANGS).filter(([k]) => k.startsWith(key.toLowerCase())).slice(0, 6)
        .map(([k, b]) => ({ icon: icon(b), title: b[0], sub: `!${k} · ${b[1]}`, acc: "Bang", primary: "Complete", fill: `!${k} ` }));
    }
    return null;
  }
  const webActions = (site) => [
    { title: "Open in Browser", keys: "enter", toast: `${site} opens in your browser` },
    { title: "Copy URL", keys: "mod+enter", toast: "The search URL is copied" },
    { title: "Open in Private Window", keys: "mod+shift+enter", toast: `${site} opens in a private window` },
  ];

  function urlRow(q) {
    if (!/^(https?:\/\/)?[a-z0-9-]+(\.[a-z0-9-]+)*\.[a-z]{2,}(\/\S*)?$/i.test(q) || /^\d/.test(q)) return null;
    return { icon: svg("globe"), title: `Open ${q}`, sub: "URL", acc: "Web", primary: "Open URL", toast: `${q} opens in your browser`, actions: webActions(q) };
  }

  // Paths: ~/Projects/ lists that folder; ⇥ steps into the selected one.
  function pathRows(q) {
    const sep = isMac() ? "/" : "\\";
    const m = q.match(/^~[\\/](.*)$/);
    if (!m) return null;
    const parts = m[1].split(/[\\/]/);
    const partial = parts.pop().toLowerCase();
    const dir = parts.filter(Boolean).join("/");
    const list = TREE[dir];
    if (!list) return [];
    return list.filter((n) => n.toLowerCase().startsWith(partial)).map((n) => {
      const isDir = !/\.\w+$/.test(n);
      const full = "~" + sep + (dir ? dir.split("/").join(sep) + sep : "") + n;
      return { icon: svg(isDir ? "folder" : "file"), title: n, sub: full, acc: isDir ? "⇥ Open" : "File", primary: isDir ? "Open Folder" : "Open",
        fill: isDir ? full + sep : null, toast: `${n} opens${isDir ? (isMac() ? " in Finder" : " in File Explorer") : ""}` };
    });
  }

  // ------------------------------------------------------------- views
  const appActions = (title) => [
    { title: "Open", keys: "enter", toast: `${title} opens` },
    { title: isMac() ? "Show in Finder" : "Show in File Explorer", keys: "mod+enter", toast: `${title} is shown in ${isMac() ? "Finder" : "File Explorer"}` },
    { title: "Show Info", keys: "mod+i", toast: `${title}'s info window opens` },
    { title: "Quit", keys: "mod+q", toast: `${title} quits` },
    { title: "Pin to This Search", keys: "mod+shift+p", toast: `${title} now comes first for what you typed` },
    { title: "Set Alias…", toast: "Give it a short name, and that name finds it first" },
    { title: "Set Hotkey…", toast: "Give it a hotkey that works from any app" },
    { title: "Add to Favorites", keys: "mod+shift+f", toast: `${title} is added to Favorites` },
    { title: "Reset Ranking", toast: `${title}'s ranking starts afresh` },
    { title: "Hide from Search", toast: `${title} won't show in search` },
    { title: "Uninstall…", toast: "It goes to the Trash, with its leftovers" },
  ];
  const cmdActions = (c) => [
    { title: c.mode || c.open ? "Open" : "Run", keys: "enter", toast: c.toast || `${c.title} opens` },
    { title: "Set Alias…", toast: "Give it a short name, and that name finds it first" },
    { title: "Set Hotkey…", toast: "Give it a hotkey that works from any app" },
    { title: "Add to Favorites", keys: "mod+shift+f", toast: `${c.title} is added to Favorites` },
    { title: "Hide from Search", toast: `${c.title} won't show in search` },
  ];

  function appItems() {
    const p = isMac() ? "mac" : "windows";
    return [...APPS[p], ...APPS.both].filter(([, ic]) => ic).map(([title, icon]) => ({
      icon, title, acc: "Application", primary: "Open", toast: `${title} opens`, actions: appActions(title),
    }));
  }
  function cmdItems() {
    return COMMANDS.filter((c) => !c.only || c.only === (isMac() ? "mac" : "windows")).map((c) => ({
      icon: svg(c.icon), title: c.title, sub: c.sub, mode: c.mode,
      acc: c.mode || c.open ? "⇥ Open" : "Command",
      primary: c.mode || c.open ? "Open" : "Run", toast: c.toast || `${c.title} opens`, actions: cmdActions(c),
    }));
  }

  function fallbackRows(q) {
    return [
      { icon: svg("findfile"), title: `Search Files for “${q}”`, sub: isMac() ? "Spotlight" : "Windows Search", acc: "Command", primary: "Search", mode: "files", modeQ: q },
      { icon: svg("sparkle"), title: `Ask AI “${q}”`, sub: "Anthropic", acc: "Command", primary: "Ask", mode: "ai", modeQ: q },
      { icon: svg("globe"), title: `Search the web for “${q}”`, sub: "DuckDuckGo", acc: "Web Search", primary: "Search", toast: `DuckDuckGo opens with “${q}”`, actions: webActions("DuckDuckGo") },
    ];
  }

  function rootView(q) {
    const t = q.trim();
    const lower = t.toLowerCase();
    if (!t) {
      const empty = cmdItems().filter((c) => ["Clipboard History", "Search Emoji", "Search Brand Icons", "BetterPalette Settings"].includes(c.title));
      return { sections: [{ title: "Commands", items: empty }], aside: "clock", hint: `${isMac() ? "⌃⌥Space" : "Ctrl+Space"} twice for Clipboard` };
    }
    const sections = [];
    const colors = colorRows(t);
    const answer = colors ? null : percentAnswer(t) || currencyAnswer(t) || unitAnswer(t) || timeAnswer(t) || dateAnswer(t) || mathAnswer(t) || translateAnswer(t);
    const bangs = bangRows(t);
    const paths = pathRows(t);
    const url = urlRow(t);
    if (colors) sections.push({ title: "Results", items: colors });
    else if (answer) sections.push({ title: null, items: [answer] });
    if (bangs) sections.push({ title: "Bangs", items: bangs });
    if (paths) sections.push({ title: paths.length ? "Folder" : "Nothing in that folder here", items: paths });
    if (url) sections.push({ title: "Results", items: [url] });
    if (!paths && !bangs) {
      const scored = [...appItems(), ...cmdItems()].map((it) => [score(it.title, lower), it]).filter(([s]) => s > 0).sort((a, b) => b[0] - a[0]).slice(0, 8).map(([, it]) => it);
      if (scored.length) sections.push({ title: "Results", items: scored });
    }
    sections.push({ title: `Use “${t}” with…`, items: fallbackRows(t) });
    return { sections, aside: "ai" };
  }

  // Modes. Each returns a view; "label" goes in the search bar.
  const MODES = {
    clip: { label: "Clipboard History", placeholder: "Search clipboard history…" },
    emoji: { label: "Emoji", placeholder: "Search emoji…" },
    files: { label: "Files", placeholder: "Search files by name…" },
    snip: { label: "Snippets", placeholder: "Search snippets…" },
    ai: { label: "Ask AI", placeholder: "Ask anything…" },
  };

  function emojiView(q) {
    const t = q.trim().toLowerCase();
    const sections = [];
    if (!t) sections.push({ title: "Recently Used", items: RECENT.map((ch) => EMOJI.flatMap((g) => g.list).find((e) => e.ch === ch)) });
    for (const grp of EMOJI) {
      const list = t ? grp.list.filter((e) => e.words.split(/[\s-]+/).some((w) => w.startsWith(t)) || e.words.includes(t)) : grp.list;
      if (list.length) sections.push({ title: grp.group, items: list });
    }
    sections.forEach((s) => (s.items = s.items.map((e) => ({ cell: e.ch, title: e.name, primary: `Paste ${e.ch}`, copy: e.ch, hintText: e.name[0].toUpperCase() + e.name.slice(1),
      actions: [{ title: "Paste", keys: "enter", copy: e.ch }, { title: "Copy", keys: "mod+enter", copy: e.ch }, { title: "Add to Favorites", keys: "mod+shift+f", toast: `${e.ch} is added to Favorites` }] }))));
    if (!sections.length) sections.push({ title: "No emoji", items: [{ icon: svg("sparkle"), title: `Ask AI for emoji: “${q}”`, sub: "AI", acc: "Command", toast: "Your AI provider suggests emoji for it" }] });
    return { sections, grid: sections.some((s) => s.items[0]?.cell), hint: "" };
  }

  function clipView(q) {
    const t = q.trim().toLowerCase();
    const f = CLIPFILTERS[state.clipFilter];
    const items = CLIPS().filter((c) => (f === "All" || c.type === f) && c.title.toLowerCase().includes(t)).map((c) => ({
      icon: c.type === "Color" ? swatch(c.title) : c.type === "Image" ? svg("image") : svg(c.type === "Link" ? "link" : c.type === "File" ? "file" : "text"),
      title: c.title, acc: c.when, clip: c, primary: `Paste to ${isMac() ? "Notes" : "Notepad"}`, copy: c.type === "Image" ? c.text : c.title,
      actions: [
        { title: `Paste to ${isMac() ? "Notes" : "Notepad"}`, keys: "enter", copy: c.title },
        { title: "Copy", keys: "mod+enter", copy: c.title },
        { title: "Paste as Plain Text", keys: "shift+enter", copy: c.title },
        { title: "Pin", keys: "mod+p", toast: "Pinned to the top of the history" },
        { title: "Edit…", keys: "mod+e", toast: "Edit it before you paste it" },
        { title: "Delete", keys: "mod+d", toast: "Deleted from the history" },
      ],
    }));
    return { sections: [{ title: "Today", items }], split: true, hint: `${CLIPS().length} items` };
  }

  function filesView(q) {
    const t = q.trim().toLowerCase();
    const items = FILES().filter(([n]) => !t || score(n, t) > 0).sort((a, b) => score(b[0], t) - score(a[0], t)).map(([n, p]) => ({
      icon: svg(/\.(png|jpg)$/.test(n) ? "image" : "file"), title: n, sub: p, acc: "File", primary: "Open", toast: `${n} opens`,
      actions: [
        { title: "Open", keys: "enter", toast: `${n} opens` },
        { title: isMac() ? "Show in Finder" : "Show in File Explorer", keys: "mod+enter", toast: `${n} is shown in its folder` },
        { title: isMac() ? "Quick Look" : "Preview", keys: isMac() ? "mod+y" : "space", toast: `A preview of ${n} opens` },
        { title: "Copy Path", keys: "mod+shift+c", copy: p + (isMac() ? "/" : "\\") + n },
        { title: "Open With…", toast: "Pick the app to open it with" },
        { title: isMac() ? "Move to Trash" : "Delete", keys: "mod+backspace", toast: "Moved to the bin, in the app" },
      ],
    }));
    return { sections: [{ title: items.length ? (isMac() ? "Spotlight" : "Windows Search") : "No files", items }], hint: isMac() ? "Name · ⇥ for Contents" : "Name · Tab for Contents" };
  }

  function snipView(q) {
    const t = q.trim().toLowerCase();
    const items = SNIPPETS().filter((s) => !t || s.kw.includes(t) || s.name.toLowerCase().includes(t)).map((s) => ({
      icon: svg("text"), title: s.name, sub: s.text.replace(/\n/g, " ⏎ "), acc: `<code>${esc(s.kw)}</code>`, primary: "Paste", copy: s.text,
      actions: [{ title: "Paste", keys: "enter", copy: s.text }, { title: "Copy", keys: "mod+enter", copy: s.text }, { title: "Edit Snippet…", keys: "mod+e", toast: "Change its text, keyword or tags" }],
    }));
    return { sections: [{ title: "Snippets", items }], hint: "Or type the keyword in any app" };
  }

  function aiView() {
    return { ai: true, sections: [], hint: "Anthropic" };
  }

  // ------------------------------------------------------------ the palette
  const palette = $("palette");
  if (!palette) return;
  const input = $("p-input"), list = $("p-list"), aside = $("p-aside"), modeEl = $("p-mode");
  const primaryEl = $("p-primary"), hintEl = $("p-hint"), actionsEl = $("p-actions"), toastEl = $("p-toast");
  const state = { mode: null, view: null, items: [], sel: 0, actions: null, actSel: 0, actFilter: "", clipFilter: 0, ai: { q: "", a: "", busy: false, timer: 0 } };

  function compute() {
    const q = input.value;
    switch (state.mode) {
      case "emoji": return emojiView(q);
      case "clip": return clipView(q);
      case "files": return filesView(q);
      case "snip": return snipView(q);
      case "ai": return aiView(q);
      default: return rootView(q);
    }
  }

  function rowHtml(it, i) {
    const num = i < 9 ? `<span class="p-num keys">${keys(`mod+${i + 1}`)}</span>` : "";
    if (it.kind === "card") {
      const half = ([b, s]) => `<div class="p-half"><b>${esc(b)}</b><span>${esc(s)}</span></div>`;
      return `<div class="p-card" role="option" id="opt-${i}" data-i="${i}">${half(it.left)}<div class="p-mid"></div>${half(it.right)}</div>`;
    }
    return `<div class="p-row" role="option" id="opt-${i}" data-i="${i}"><span class="p-ic">${it.icon || ""}</span><span class="p-title">${esc(it.title)}</span>${it.sub ? `<span class="p-sub">${esc(it.sub)}</span>` : '<span class="p-sub"></span>'}<span class="p-acc">${it.acc || ""}</span>${num}</div>`;
  }

  function render() {
    const v = (state.view = compute());
    const items = [];
    let out = "";
    if (v.ai) {
      out = `<div class="p-ai">${state.ai.q ? `<div class="q">${esc(state.ai.q)}</div><div id="ai-out">${esc(state.ai.a)}</div>` : `<div class="q">Ask anything, then press ↵. There's no model behind this page; in the app, the provider you pick answers here.</div>`}</div>`;
    } else if (v.split) {
      const sec = v.sections[0];
      const filt = CLIPFILTERS.map((f, i) => `<span class="${i === state.clipFilter ? "on" : ""}">${f}</span>`).join("");
      let rows = "";
      sec.items.forEach((it) => { items.push(it); rows += rowHtml(it, items.length - 1); });
      out = `<div class="p-split"><div class="p-list"><div class="p-filters">${filt}</div><div class="p-sec">${sec.title}</div>${rows || '<div class="p-sec">Nothing matches</div>'}</div><div class="p-prev" id="p-prev"></div></div>`;
    } else {
      for (const sec of v.sections) {
        if (sec.title) out += `<div class="p-sec">${esc(sec.title)}</div>`;
        if (sec.items[0]?.cell) {
          out += `<div class="p-grid">`;
          for (const it of sec.items) { items.push(it); out += `<div class="p-cell" role="option" id="opt-${items.length - 1}" data-i="${items.length - 1}" title="${esc(it.title)}">${it.cell}</div>`; }
          out += `</div>`;
        } else {
          for (const it of sec.items) { items.push(it); out += rowHtml(it, items.length - 1); }
        }
      }
    }
    list.innerHTML = out;
    state.items = items;
    state.sel = Math.min(state.sel, Math.max(0, items.length - 1));
    // aside
    if (v.aside === "clock") aside.innerHTML = `${svg("clock")}<span id="p-clock">${clock()}</span>`;
    else if (v.aside === "ai") aside.innerHTML = `Ask AI ${keys("tab")}`;
    else if (state.mode === "clip") aside.innerHTML = `<span class="p-dim">${keys("tab")}</span>`;
    else aside.innerHTML = "";
    updateSel(false);
  }

  const clock = () => {
    const d = new Date();
    return `${d.toLocaleDateString(undefined, { weekday: "short", month: "short", day: "numeric" })} · ${d.toLocaleTimeString(undefined, { hour: "numeric", minute: "2-digit" })}`;
  };
  setInterval(() => { const c = $("p-clock"); if (c) c.textContent = clock(); }, 20000);

  function updateSel(scroll = true) {
    list.querySelectorAll(".sel").forEach((e) => e.classList.remove("sel"));
    const it = state.items[state.sel];
    const el = it && $(`opt-${state.sel}`);
    if (el) { el.classList.add("sel"); if (scroll) el.scrollIntoView({ block: "nearest" }); input.setAttribute("aria-activedescendant", el.id); }
    else input.removeAttribute("aria-activedescendant");
    const v = state.view;
    primaryEl.textContent = v.ai ? (state.ai.q ? "Copy Answer" : "Send") : it ? it.primary || "Open" : state.mode ? "Open" : "Run";
    hintEl.innerHTML = it?.hintText ? esc(it.hintText) : v.hint ? (v.ai ? `<i class="live"></i>` : "") + esc(v.hint) : "";
    if (v.split) preview(it);
  }

  function preview(it) {
    const p = $("p-prev");
    if (!p) return;
    if (!it) { p.innerHTML = ""; return; }
    const c = it.clip;
    const body = c.type === "Color" ? `<div class="pv" style="background:${c.title};color:#fff;font-weight:600">${c.title}</div>`
      : c.type === "Image" ? `<div class="pv" style="background:#fff;color:#111;font:700 22px/1.2 var(--sans)">${esc(c.text)}</div>`
      : `<div class="pv" style="background:rgba(255,255,255,0.03);${c.type === "Text" && /--|\(/.test(c.title) ? "font-family:var(--mono)" : ""}">${esc(c.title)}</div>`;
    const info = [["Application", c.app], ["Type", c.type], c.type === "Image" ? ["Dimensions", "520 × 120"] : ["Characters", String(c.title.length)], ["Copied", c.when === "Yesterday" || c.when === "Mon" ? c.when : `${c.when} ago`]];
    p.innerHTML = `${body}<dl>${info.map(([k, v]) => `<dt>${k}</dt><dd>${esc(v)}</dd>`).join("")}</dl>`;
  }

  function enterMode(m, q = "") {
    state.mode = m;
    state.sel = 0;
    state.clipFilter = 0;
    modeEl.hidden = false;
    modeEl.textContent = MODES[m].label;
    modeEl.classList.toggle("on", m === "ai");
    input.placeholder = MODES[m].placeholder;
    input.value = q;
    if (m === "ai") { clearTimeout(state.ai.timer); state.ai = { q: "", a: "", busy: false, timer: 0 }; }
    render();
    if (m === "ai" && q) askAI();
  }
  function leaveMode() {
    clearTimeout(state.ai.timer);
    state.mode = null;
    state.sel = 0;
    modeEl.hidden = true;
    input.placeholder = "Search, calculate, ask anything…";
    input.value = "";
    render();
  }

  function onInput() {
    if (!state.mode) {
      const m = input.value.match(/^(cb|e|emoji|f|sn|ai|ask)\s(.*)$/i);
      if (m) { enterMode({ cb: "clip", e: "emoji", emoji: "emoji", f: "files", sn: "snip", ai: "ai", ask: "ai" }[m[1].toLowerCase()], m[2]); return; }
    }
    if (state.mode === "ai" && state.ai.q && !state.ai.busy) { /* typing a new question */ state.ai.q = ""; state.ai.a = ""; }
    state.sel = 0;
    render();
  }
  input.addEventListener("input", onInput);

  // Ask AI: there is no model behind the page, so it explains itself, word by word.
  function askAI() {
    const q = input.value.trim();
    if (!q) return;
    const mod = isMac() ? "⌘↵" : "Ctrl+Enter";
    const sh = isMac() ? "⇧↵" : "Shift+Enter";
    const ans = /^(hi|hello|hey)\b/i.test(q)
      ? `Hello! This is Ask AI, on a web page with no model behind it. In BetterPalette, the provider you choose answers right here, and the words stream in as they're written.`
      : `There's no model behind this page, so here's what happens in the app: “${q}” goes to the provider you chose (Apple Intelligence on the Mac, Ollama, an OpenAI-compatible server or Anthropic) and nowhere else. The answer streams in here. ${mod} copies it, ${sh} pastes it into the app you were in, and the chat is saved.`;
    clearTimeout(state.ai.timer);
    state.ai = { q, a: "", busy: true, timer: 0 };
    input.value = "";
    render();
    const words = ans.split(" ");
    let k = 0;
    const step = () => {
      if (state.mode !== "ai" || state.ai.q !== q) return;
      state.ai.a = words.slice(0, ++k).join(" ");
      const o = $("ai-out");
      if (o) o.textContent = state.ai.a;
      if (k < words.length) state.ai.timer = setTimeout(step, 28 + Math.random() * 40);
      else { state.ai.busy = false; updateSel(false); }
    };
    step();
  }

  // ------------------------------------------------------------- running
  function toast(msg) {
    toastEl.textContent = msg;
    toastEl.classList.add("on");
    clearTimeout(toast.t);
    toast.t = setTimeout(() => toastEl.classList.remove("on"), 2200);
  }
  async function copy(text, label) {
    try { await navigator.clipboard.writeText(text); toast(`Copied ${label || text}`); }
    catch { toast(`${label || text} would be copied`); }
  }

  function run(it, how = "main") {
    if (!it) return;
    if (how !== "main" && it.actions) {
      const a = it.actions.find((x) => x.keys === (how === "second" ? "mod+enter" : "shift+enter"));
      if (a) return runAction(a, it);
    }
    if (it.fill) { input.value = it.fill; onInput(); input.focus(); return; }
    if (it.mode) return enterMode(it.mode, it.modeQ || "");
    if (it.copy != null) return copy(it.copy, it.clip?.type === "Image" ? "the text in the image" : undefined);
    toast(`In the app: ${it.toast || it.title}`);
  }
  function runAction(a, it) {
    closeActions();
    if (a.copy != null) return copy(a.copy);
    toast(`In the app: ${a.toast || `${a.title} ${it.title}`}`);
  }

  // Action panel (⌘K): type to filter, ↑↓, ↵, Esc.
  function openActions() {
    const it = state.items[state.sel];
    if (!it) return;
    state.actions = it.actions || [{ title: it.primary || "Open", keys: "enter", toast: it.toast || it.title }, { title: "Add to Favorites", keys: "mod+shift+f", toast: `${it.title} is added to Favorites` }];
    state.actSel = 0;
    state.actFilter = "";
    drawActions();
  }
  function shownActions() {
    const f = state.actFilter.toLowerCase();
    return state.actions.filter((a) => !f || score(a.title, f) > 0);
  }
  function drawActions() {
    const it = state.items[state.sel];
    const shown = shownActions();
    actionsEl.hidden = false;
    actionsEl.innerHTML = `<div class="a-h">${esc(it.title)}</div>` +
      shown.map((a, i) => `<div class="a-row${i === state.actSel ? " sel" : ""}" data-a="${i}"><span>${esc(a.title)}</span>${a.keys ? `<span class="keys">${keys(a.keys)}</span>` : ""}</div>`).join("") +
      `<div class="a-filter">${state.actFilter ? esc(state.actFilter) : "Search for actions…"}</div>`;
  }
  function closeActions() { state.actions = null; actionsEl.hidden = true; }
  actionsEl.addEventListener("mousedown", (e) => {
    const r = e.target.closest("[data-a]");
    if (!r) return;
    e.preventDefault();
    runAction(shownActions()[+r.dataset.a], state.items[state.sel]);
  });

  // ------------------------------------------------------------ keyboard
  const isMod = (e) => (isMac() ? e.metaKey : e.ctrlKey);
  let numTimer = 0;

  function gridCols() {
    const g = list.querySelector(".p-grid");
    return g ? getComputedStyle(g).gridTemplateColumns.split(" ").length : 1;
  }
  function move(d) {
    const n = state.items.length;
    if (!n) return;
    state.sel = Math.max(0, Math.min(n - 1, state.sel + d));
    updateSel();
  }
  function jumpSection(dir) {
    const starts = [];
    list.querySelectorAll(".p-sec").forEach((s) => { let e = s.nextElementSibling; if (e?.classList.contains("p-grid")) e = e.firstElementChild; if (e?.dataset.i) starts.push(+e.dataset.i); });
    const next = dir > 0 ? starts.find((s) => s > state.sel) : [...starts].reverse().find((s) => s < state.sel);
    if (next != null) { state.sel = next; updateSel(); }
  }

  input.addEventListener("keydown", (e) => {
    stopDemo();
    const k = e.key;
    if (state.actions) {
      const shown = shownActions();
      if (k === "ArrowDown" || (e.ctrlKey && k === "n")) { state.actSel = Math.min(shown.length - 1, state.actSel + 1); drawActions(); }
      else if (k === "ArrowUp" || (e.ctrlKey && k === "p")) { state.actSel = Math.max(0, state.actSel - 1); drawActions(); }
      else if (k === "Enter") { if (shown[state.actSel]) runAction(shown[state.actSel], state.items[state.sel]); }
      else if (k === "Escape" || (isMod(e) && k.toLowerCase() === "k")) closeActions();
      else if (k === "Backspace") { state.actFilter = state.actFilter.slice(0, -1); state.actSel = 0; drawActions(); }
      else if (k.length === 1 && !isMod(e)) { state.actFilter += k; state.actSel = 0; drawActions(); }
      else return;
      e.preventDefault();
      return;
    }
    const grid = state.view?.grid;
    if (isMod(e) && k.toLowerCase() === "k") { e.preventDefault(); openActions(); return; }
    if (isMod(e) && /^[1-9]$/.test(k)) { e.preventDefault(); const it = state.items[+k - 1]; if (it) { state.sel = +k - 1; updateSel(); run(it); } return; }
    if (e.altKey && (k === "ArrowDown" || k === "ArrowUp")) { e.preventDefault(); jumpSection(k === "ArrowDown" ? 1 : -1); return; }
    if (k === "ArrowDown" || (e.ctrlKey && k === "n")) { e.preventDefault(); move(grid ? gridCols() : 1); return; }
    if (k === "ArrowUp" || (e.ctrlKey && k === "p")) { e.preventDefault(); move(grid ? -gridCols() : -1); return; }
    if (grid && (k === "ArrowRight" || k === "ArrowLeft")) { e.preventDefault(); move(k === "ArrowRight" ? 1 : -1); return; }
    if (k === "Enter") {
      e.preventDefault();
      if (state.mode === "ai") { if (input.value.trim()) askAI(); else if (state.ai.a) copy(state.ai.a, "the answer"); return; }
      run(state.items[state.sel], isMod(e) ? "second" : e.shiftKey ? "third" : "main");
      return;
    }
    if (k === "Tab") {
      e.preventDefault();
      if (state.mode === "clip") { state.clipFilter = (state.clipFilter + (e.shiftKey ? CLIPFILTERS.length - 1 : 1)) % CLIPFILTERS.length; state.sel = 0; render(); return; }
      if (state.mode) return;
      const it = state.items[state.sel];
      if (it?.fill) { input.value = it.fill; onInput(); return; }
      if (it?.mode && !it.modeQ) { enterMode(it.mode); return; }
      if (input.value.trim()) enterMode("ai", input.value.trim());
      return;
    }
    if (k === "Escape") {
      e.preventDefault();
      if (input.value) { input.value = ""; onInput(); }
      else if (state.mode) leaveMode();
      else { input.blur(); toast("In the app: Esc on an empty search closes the palette"); }
      return;
    }
    if (k === "Backspace" && !input.value && state.mode) { e.preventDefault(); leaveMode(); return; }
    if ((k === "Meta" && isMac()) || (k === "Control" && !isMac())) {
      clearTimeout(numTimer);
      numTimer = setTimeout(() => palette.classList.add("nums"), 220);
    } else clearTimeout(numTimer);
  });
  input.addEventListener("keyup", (e) => { if (e.key === "Meta" || e.key === "Control") { clearTimeout(numTimer); palette.classList.remove("nums"); } });
  input.addEventListener("blur", () => { palette.classList.remove("nums"); closeActions(); });

  list.addEventListener("mousemove", (e) => {
    const r = e.target.closest("[data-i]");
    if (r && +r.dataset.i !== state.sel) { state.sel = +r.dataset.i; updateSel(false); }
  });
  list.addEventListener("mousedown", (e) => e.preventDefault()); // keep the caret in the search bar
  list.addEventListener("click", (e) => {
    const r = e.target.closest("[data-i]");
    stopDemo();
    input.focus();
    if (r) run(state.items[+r.dataset.i]);
  });
  palette.addEventListener("pointerdown", (e) => { stopDemo(); if (e.target !== input && !e.target.closest("[data-a]")) setTimeout(() => input.focus()); });

  // Try-chips and answer cards fill the palette.
  function tryQuery(q) {
    stopDemo();
    if (state.mode) leaveMode();
    input.value = q;
    onInput();
    input.focus({ preventScroll: true });
    const r = palette.getBoundingClientRect();
    if (r.top < 60 || r.bottom > innerHeight) palette.scrollIntoView({ behavior: reduced ? "auto" : "smooth", block: "center" });
  }
  document.querySelectorAll("[data-q]").forEach((b) => b.addEventListener("click", () => tryQuery(b.dataset.q)));

  // ⌘K or / anywhere on the page opens the palette, unless the keycap section is on screen.
  let keysVisible = false;
  document.addEventListener("keydown", (e) => {
    if (e.target === input || e.target.closest?.("input, textarea")) return;
    if (!keysVisible && ((isMod(e) && e.key.toLowerCase() === "k") || e.key === "/")) {
      e.preventDefault();
      stopDemo();
      palette.scrollIntoView({ behavior: reduced ? "auto" : "smooth", block: "center" });
      input.focus({ preventScroll: true });
    }
  });

  // ---------------------------------------------------------------- demo
  // Types a few queries into the palette until someone touches it.
  const DEMO = ["vsc", "2*(3+4)^2", "100 usd", "time in tokyo", "#a46bff", "!yt lofi", "e party", "5 km to mi", "days until 25 dec", "translate thank you to japanese"];
  let demoOn = !reduced, demoVisible = true;
  function stopDemo() {
    if (!demoOn) return;
    demoOn = false;
    const h = $("try-hint");
    if (h) h.style.opacity = "0.5";
  }
  async function demo() {
    await sleep(900);
    for (let n = 0; demoOn; n = (n + 1) % DEMO.length) {
      for (const ch of n === 0 && isMac() ? "saf" : DEMO[n]) {
        while (demoOn && !demoVisible) await sleep(300);
        if (!demoOn) return;
        input.value += ch;
        onInput();
        await sleep(55 + Math.random() * 60);
      }
      await sleep(2300);
      if (!demoOn) return;
      if (state.mode) leaveMode(); else { input.value = ""; onInput(); }
      await sleep(450);
    }
  }
  // Off screen, the palette lets go of the keyboard, so keys reach the rest of the page.
  new IntersectionObserver(([en]) => {
    demoVisible = en.isIntersecting;
    if (!en.isIntersecting && document.activeElement === input) input.blur();
  }, { threshold: 0.3 }).observe(palette);

  // --------------------------------------------------------------- platform
  function setPlatform(p) {
    root.dataset.platform = p;
    try { localStorage.setItem("bp-platform", p); } catch {}
    render();
  }
  document.querySelectorAll("[data-set-platform]").forEach((b) => b.addEventListener("click", () => setPlatform(b.dataset.setPlatform)));

  render();
  demo();

  // --------------------------------------------------------- the rest of the page

  // Live answer cards.
  const live = (k, v) => { const el = document.querySelector(`[data-live="${k}"]`); if (el) el.textContent = v; };
  try { live("paris-tokyo", convertWall(15, 0, null, CITIES.paris, CITIES.tokyo).to); } catch {}
  { const d = new Date(); d.setDate(d.getDate() + 45); live("in45", d.toLocaleDateString(undefined, { day: "numeric", month: "short", year: "numeric" })); }

  // Keycaps light up when pressed while the section is on screen.
  const keygrid = $("keygrid");
  if (keygrid) {
    new IntersectionObserver(([en]) => (keysVisible = en.isIntersecting), { threshold: 0.2 }).observe(keygrid);
    document.addEventListener("keydown", (e) => {
      if (!keysVisible || e.target === input) return;
      const mod = isMod(e);
      let id = null;
      if (e.key === "Enter") id = mod ? "Mod+Enter" : e.shiftKey ? "Shift+Enter" : "Enter";
      else if (mod && e.key.toLowerCase() === "k") { id = "Mod+k"; e.preventDefault(); }
      else if (e.key === "Tab") id = "Tab";
      else if (e.key === "Escape") id = "Escape";
      else if (e.altKey && /^Arrow(Up|Down)$/.test(e.key)) id = "Alt+Arrow";
      else if ((e.key === "Meta" && isMac()) || (e.key === "Control" && !isMac())) id = "Mod";
      const row = id && keygrid.querySelector(`[data-k="${id}"]`);
      if (!row) return;
      row.classList.add("hit");
      clearTimeout(row._t);
      row._t = setTimeout(() => row.classList.remove("hit"), 650);
    });
  }

  // Snippet expansion, on a loop.
  const ex = $("ex-text");
  if (ex && !reduced) {
    const runs = [[";shrug", "¯\\_(ツ)_/¯"], [";date", today()], [";addr", "14 Mill Lane, Bristol"], [";meet", "Does Thursday at 3 work?"]];
    (async () => {
      for (let n = 0; ; n = (n + 1) % runs.length) {
        const [kw, out] = runs[n];
        ex.textContent = "";
        await sleep(700);
        for (const ch of kw) { ex.textContent += ch; await sleep(120); }
        await sleep(350);
        ex.innerHTML = `<b>${esc(out)}</b>`;
        await sleep(2200);
      }
    })();
  } else if (ex) ex.innerHTML = "<b>¯\\_(ツ)_/¯</b>";

  // The AI mock types its answer once it's on screen.
  const aiT = $("ai-typing");
  if (aiT) {
    const text = "Two things after 3: the design review at 3:30 with Sam, and the dentist at 5:15. The evening is free.";
    if (reduced) aiT.textContent = text;
    else {
      const io = new IntersectionObserver(async ([en]) => {
        if (!en.isIntersecting) return;
        io.disconnect();
        await sleep(900);
        for (const w of text.split(" ")) { aiT.textContent += (aiT.textContent ? " " : "") + w; await sleep(70 + Math.random() * 60); }
      }, { threshold: 0.5 });
      io.observe(aiT);
    }
  }

  // Sections ease in as they arrive.
  if (!reduced && "IntersectionObserver" in window) {
    const els = document.querySelectorAll(".section .head, .cards, .bento .tile, .keygrid, .split > *, .stats, .facts, .plats, .manual-in");
    const io = new IntersectionObserver((ens) => ens.forEach((en) => { if (en.isIntersecting) { en.target.classList.add("in"); io.unobserve(en.target); } }), { threshold: 0.12 });
    els.forEach((el) => { el.classList.add("reveal"); io.observe(el); });
  }
})();

// Download: copy the install commands, and say which version each download is (from the site's own manifests).
document.querySelectorAll(".cmd .copy").forEach((b) => {
  b.addEventListener("click", () => {
    const text = document.getElementById(b.dataset.copy).textContent;
    const done = () => { b.textContent = "Copied"; setTimeout(() => (b.textContent = "Copy"), 1400); };
    if (navigator.clipboard) navigator.clipboard.writeText(text).then(done, () => {});
  });
});
document.querySelectorAll(".dlver").forEach((el) => {
  fetch(el.dataset.manifest, { cache: "no-store" })
    .then((r) => (r.ok ? r.json() : null))
    .then((m) => { el.textContent = m ? `Version ${m.version}, ${Math.round(m.size / 1048576)} MB.` : "Not published yet."; })
    .catch(() => {});
});
