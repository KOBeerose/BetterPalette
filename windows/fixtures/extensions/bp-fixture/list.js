"use strict";
// View command: a List with two sections, accessories, item detail, a search-bar dropdown and actions.
const React = require("react");
const api = require("@raycast/api");
const h = React.createElement;
const { List, ActionPanel, Action, Icon, Color } = api;

function Command() {
	const [kind, setKind] = React.useState("all");
	const fruit = kind === "veg" ? [] : ["Apple", "Banana", "Cherry"];
	const veg = kind === "fruit" ? [] : ["Carrot", "Leek"];
	const item = (name, i) =>
		h(List.Item, {
			key: name,
			id: name.toLowerCase(),
			title: name,
			subtitle: `item ${i + 1}`,
			keywords: [name.slice(0, 2).toLowerCase() + "-kw"],
			icon: Icon.Star,
			accessories: [{ text: `#${i + 1}` }, { tag: { value: "tag", color: Color.Green } }],
			detail: h(List.Item.Detail, { markdown: `# ${name}\n\nA **${name.toLowerCase()}**.` }),
			actions: h(
				ActionPanel,
				null,
				h(Action, { title: "Choose", onAction: () => api.showHUD(`Chose ${name}`) }),
				h(Action.CopyToClipboard, { title: "Copy Name", content: name }),
				h(Action, {
					title: "Show Toast",
					shortcut: { modifiers: ["cmd"], key: "t" },
					onAction: () => api.showToast({ style: api.Toast.Style.Success, title: `Toast ${name}` }),
				}),
			),
		});
	return h(
		List,
		{
			navigationTitle: "Fixture List",
			searchBarPlaceholder: "Search fixture rows",
			searchBarAccessory: h(
				List.Dropdown,
				{ tooltip: "Kind", onChange: setKind },
				h(List.Dropdown.Item, { title: "All", value: "all" }),
				h(List.Dropdown.Item, { title: "Fruit", value: "fruit" }),
				h(List.Dropdown.Item, { title: "Vegetables", value: "veg" }),
			),
		},
		h(List.Section, { title: "Fruit", subtitle: String(fruit.length) }, fruit.map(item)),
		h(List.Section, { title: "Vegetables" }, veg.map(item)),
	);
}

module.exports = { default: Command };
