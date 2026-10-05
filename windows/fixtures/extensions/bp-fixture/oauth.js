"use strict";
// No-view command: a PKCE sign-in against a local mock (its base URL is the `base` argument). Asks for the stored
// tokens first; without any it authorizes, exchanges the code (with the PKCE verifier) and stores the tokens.
const api = require("@raycast/api");
const { OAuth } = api;

const client = new OAuth.PKCEClient({
	redirectMethod: OAuth.RedirectMethod.Web,
	providerName: "Mock Provider",
	providerId: "mock",
	description: "Sign in to the mock",
});

async function signIn(props) {
	const base = (props.arguments && props.arguments.base) || "";
	try {
		let tokens = await client.getTokens();
		if (tokens && tokens.accessToken) {
			await api.showHUD(`Already signed in: ${tokens.accessToken}`);
			return;
		}
		const request = await client.authorizationRequest({ endpoint: `${base}/oauth/authorize`, clientId: "bp-fixture", scope: "read" });
		const { authorizationCode } = await client.authorize(request);
		const response = await fetch(`${base}/oauth/token`, {
			method: "POST",
			headers: { "Content-Type": "application/x-www-form-urlencoded" },
			body: new URLSearchParams({
				grant_type: "authorization_code",
				client_id: "bp-fixture",
				code: authorizationCode,
				code_verifier: request.codeVerifier,
				redirect_uri: request.redirectURI,
			}).toString(),
		});
		const json = await response.json();
		if (!response.ok) throw new Error(`token endpoint: ${json.error || response.status}`);
		await client.setTokens(json);
		tokens = await client.getTokens();
		await api.showHUD(`Signed in: ${tokens.accessToken} refresh ${tokens.refreshToken} expired ${tokens.isExpired()}`);
	} catch (error) {
		await api.showHUD(`OAuth failed: ${error.message}`);
	}
}

module.exports = { default: signIn };
