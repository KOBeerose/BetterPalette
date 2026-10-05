"use strict";
// View command: a Form with text, password, text area, checkbox, dropdown, date and file-picker fields; submitting shows a toast
// with every value it received.
const React = require("react");
const api = require("@raycast/api");
const h = React.createElement;
const { Form, ActionPanel, Action } = api;

function Command() {
	const submit = (values) => {
		const date = values.when ? new Date(values.when).toISOString().slice(0, 10) : "none";
		return api.showToast({
			style: api.Toast.Style.Success,
			title: `name=${values.name} secret=${values.secret ? "set" : "empty"} notes=${values.notes} agree=${values.agree} size=${values.size} when=${date} files=${(values.files || []).join(",")}`,
		});
	};
	return h(
		Form,
		{ navigationTitle: "Fixture Form", actions: h(ActionPanel, null, h(Action.SubmitForm, { title: "Submit Fixture", onSubmit: submit })) },
		h(Form.Description, { title: "About", text: "Every common field" }),
		h(Form.TextField, { id: "name", title: "Name", placeholder: "Your name", defaultValue: "Ada" }),
		h(Form.PasswordField, { id: "secret", title: "Secret" }),
		h(Form.TextArea, { id: "notes", title: "Notes", defaultValue: "" }),
		h(Form.Checkbox, { id: "agree", title: "Agree", label: "I agree", defaultValue: false }),
		h(
			Form.Dropdown,
			{ id: "size", title: "Size", defaultValue: "m" },
			h(Form.Dropdown.Item, { title: "Small", value: "s" }),
			h(Form.Dropdown.Item, { title: "Medium", value: "m" }),
			h(Form.Dropdown.Item, { title: "Large", value: "l" }),
		),
		h(Form.DatePicker, { id: "when", title: "When" }),
		h(Form.FilePicker, { id: "files", title: "Folder", allowMultipleSelection: false, canChooseDirectories: true, canChooseFiles: false }),
	);
}

module.exports = { default: Command };
