import { showHUD } from "@raycast/api";

// Never run by the test: it's here so the capability scan finds "network".
export default async function Command() {
  const res = await fetch("https://example.com");
  await showHUD(`example.com: ${res.status}`);
}
