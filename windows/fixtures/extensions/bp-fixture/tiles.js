"use strict";
// View command: a Grid the palette draws as tiles. One section of local content with its own columns, aspect ratio and
// inset (a PNG and two SVGs from assets/, an emoji, a built-in icon, a colour), then 240 generated SVG tiles (data:
// URIs, no network) so lazy loading, scrolling and the bounded image cache can be checked.
const React = require("react");
const api = require("@raycast/api");
const h = React.createElement;
const { Grid, ActionPanel, Action, Icon } = api;

const hex = (n) => n.toString(16).padStart(2, "0");
const colour = (i) => `#${hex((i * 53) % 256)}${hex((i * 97 + 80) % 256)}${hex((i * 31 + 160) % 256)}`;
const generated = (i) =>
	"data:image/svg+xml;utf8," +
	encodeURIComponent(
		`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><rect x="4" y="4" width="56" height="56" rx="14" fill="${colour(i)}"/>` +
			`<circle cx="${16 + ((i * 7) % 32)}" cy="${16 + ((i * 11) % 32)}" r="10" fill="#ffffff" fill-opacity="0.85"/></svg>`,
	);

const copy = (text) => h(ActionPanel, null, h(Action.CopyToClipboard, { title: "Copy Name", content: text }));

function Command() {
	const local = [
		["png", "Icon", "PNG", "icon.png"],
		["svg", "Logo", "SVG", "logo.svg"],
		["wide", "Banner", "wide SVG", "banner.svg"],
		["emoji", "Palette", "emoji", "🎨"],
		["builtin", "Star", "built-in icon", Icon.Star],
		["colour", "Teal", "#12A594", { color: "#12A594" }],
	];
	return h(
		Grid,
		{ columns: 6, navigationTitle: "Fixture Tiles", searchBarPlaceholder: "Search tiles" },
		h(
			Grid.Section,
			{ title: "Local", subtitle: "6", columns: 3, aspectRatio: "3/2", inset: Grid.Inset.Small },
			local.map(([id, title, subtitle, content]) => h(Grid.Item, { key: id, id, title, subtitle, content, actions: copy(title) })),
		),
		h(
			Grid.Section,
			{ title: "Generated" },
			Array.from({ length: 240 }, (_, i) =>
				h(Grid.Item, { key: `g${i}`, id: `g${i}`, title: `Tile ${i + 1}`, content: generated(i), actions: copy(`Tile ${i + 1}`) }),
			),
		),
	);
}

module.exports = { default: Command };
