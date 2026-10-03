// BetterPalette's Windows-only additions to the extension runtime, preloaded with `node -r` after the Mac's
// bp-overlay.js (Extensions/ExtensionHost.cs). Node runs preloads in the manager and in every extension worker.
//
// child_process: an extension whose install-time scan didn't find child_process runs in an AppContainer, where
// libuv's spawn can't create its \\.\pipe\uv\… pipes and retries forever on ERROR_ACCESS_DENIED (a 100% CPU spin).
// With BP_CHILD_PROCESS=deny, every way of starting a program fails at once instead, with an error that says why.
//
// fs.realpathSync: Node's JavaScript realpath lstat()s every component from the drive root, and an AppContainer may not
// read C:\ itself, so it fails with EPERM. ExtensionHost passes --preserve-symlinks(-main) so Node's own loaders skip
// it; this falls back to the native realpath (GetFinalPathNameByHandle on the file alone) for everyone else.
"use strict";

{
	const fs = require("node:fs");
	const js = fs.realpathSync;
	const patched = function realpathSync(path, options) {
		try {
			return js(path, options);
		} catch (error) {
			if (error && error.code === "EPERM") return fs.realpathSync.native(path, options);
			throw error;
		}
	};
	patched.native = js.native;
	fs.realpathSync = patched;
	const jsAsync = fs.realpath;
	const patchedAsync = function realpath(path, options, callback) {
		if (typeof options === "function") [options, callback] = [undefined, options];
		jsAsync(path, options, (error, resolved) => {
			if (error && error.code === "EPERM") return jsAsync.native(path, options, callback);
			callback(error, resolved);
		});
	};
	patchedAsync.native = jsAsync.native;
	fs.realpath = patchedAsync;
}

if (process.env.BP_CHILD_PROCESS === "deny") {
	const cp = require("node:child_process");
	const deny = (name) =>
		function denied() {
			const error = new Error(
				`Running programs (child_process.${name}) isn't allowed for this extension: its install-time scan didn't find it. Reinstall it with windows\\install-extension.ps1 if it needs to.`,
			);
			error.code = "EPERM";
			throw error;
		};
	for (const name of ["spawn", "spawnSync", "exec", "execSync", "execFile", "execFileSync", "fork"]) {
		cp[name] = deny(name);
	}
	try {
		require("node:module").syncBuiltinESMExports();
	} catch {}
}
