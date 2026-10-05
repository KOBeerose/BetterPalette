"use strict";
// No-view command: asks AI.ask (answered by BetterPalette's provider; the self-test points it at the local mock),
// counts the streamed chunks and reports environment.canAccess(AI).
const api = require("@raycast/api");

async function ask() {
	const access = api.environment.canAccess(api.AI);
	try {
		let chunks = 0;
		const request = api.AI.ask("bp-fixture-ai: greet the fixture", { creativity: "low" });
		request.on("data", () => chunks++);
		const answer = await request;
		await api.showHUD(`AI: ${answer} (streamed ${chunks > 0}, access ${access})`);
	} catch (error) {
		await api.showHUD(`AI failed (access ${access}): ${error.message}`);
	}
}

module.exports = { default: ask };
