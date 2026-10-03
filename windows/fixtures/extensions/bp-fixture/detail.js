"use strict";
// View command: a Detail with markdown (heading, list, code, table, link) and metadata.
const React = require("react");
const api = require("@raycast/api");
const h = React.createElement;
const { Detail, ActionPanel, Action } = api;

const markdown = [
	"# Fixture Detail",
	"",
	"Some **bold** and *italic* text with `code` and a [link](https://example.com).",
	"",
	"- first",
	"- second",
	"",
	"```",
	"const x = 1;",
	"```",
	"",
	"| Key | Value |",
	"|-----|-------|",
	"| a   | 1     |",
].join("\n");

function Command() {
	return h(Detail, {
		markdown,
		navigationTitle: "Fixture Detail",
		metadata: h(
			Detail.Metadata,
			null,
			h(Detail.Metadata.Label, { title: "Status", text: "Ready" }),
			h(Detail.Metadata.Separator, null),
			h(Detail.Metadata.Link, { title: "Docs", text: "example.com", target: "https://example.com" }),
		),
		actions: h(ActionPanel, null, h(Action, { title: "Say Hi", onAction: () => api.showHUD("Hi from the detail") })),
	});
}

module.exports = { default: Command };
