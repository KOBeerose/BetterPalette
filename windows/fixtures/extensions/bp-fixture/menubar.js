"use strict";
// Menu-bar command: a MenuBarExtra with items, a section, a submenu and a separator. On Windows it is a submenu of
// BetterPalette's tray menu; each run is one short-lived process.
const React = require("react");
const api = require("@raycast/api");
const h = React.createElement;
const { MenuBarExtra, Icon } = api;

function Command() {
	return h(
		MenuBarExtra,
		{ title: "Fixture 3", tooltip: "Fixture menu", icon: Icon.Star },
		h(MenuBarExtra.Item, { title: "Say Hi", subtitle: "greets", onAction: () => api.showHUD("Menu hi") }),
		h(
			MenuBarExtra.Section,
			{ title: "Clipboard" },
			h(MenuBarExtra.Item, { title: "Copy & Go", onAction: () => api.Clipboard.copy("from the menu") }),
			h(MenuBarExtra.Item, { title: "Disabled" }),
		),
		h(MenuBarExtra.Submenu, { title: "More" }, h(MenuBarExtra.Item, { title: "Deep", onAction: () => api.showHUD("Deep hi") })),
		h(MenuBarExtra.Separator),
		h(MenuBarExtra.Item, { title: `Mode ${api.environment.commandMode}`, onAction: () => api.showHUD("Last") }),
	);
}

module.exports = { default: Command };
