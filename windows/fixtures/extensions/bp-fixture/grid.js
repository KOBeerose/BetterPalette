"use strict";
// View command: a Grid of colour tiles and asset images in two sections (the palette draws it as a list).
const React = require("react");
const api = require("@raycast/api");
const h = React.createElement;
const { Grid, ActionPanel, Action } = api;

const colors = [
	["Red", "#E5484D"],
	["Green", "#30A46C"],
	["Blue", "#0091FF"],
	["Amber", "#FFB224"],
];

function Command() {
	return h(
		Grid,
		{ columns: 4, navigationTitle: "Fixture Grid", searchBarPlaceholder: "Search colours" },
		h(
			Grid.Section,
			{ title: "Colours" },
			colors.map(([name, hex]) =>
				h(Grid.Item, {
					key: name,
					id: name,
					title: name,
					subtitle: hex,
					content: { color: hex },
					actions: h(ActionPanel, null, h(Action.CopyToClipboard, { title: "Copy Hex", content: hex })),
				}),
			),
		),
		h(Grid.Section, { title: "Assets" }, h(Grid.Item, { key: "icon", id: "icon", title: "Icon", content: "icon.png" })),
	);
}

module.exports = { default: Command };
