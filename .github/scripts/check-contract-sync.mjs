// Fails when the OpenAPI contract, the PC app and the TV app disagree on the API version or port.
// The contract is shared as a document only (no shared runtime code), so this is the sync guard.
import { readFileSync } from "node:fs";

const read = (p) => readFileSync(new URL(`../../${p}`, import.meta.url), "utf8");
const must = (text, re, what) => {
  const m = text.match(re);
  if (!m) {
    console.error(`Could not find ${what}`);
    process.exit(2);
  }
  return m[1];
};

const spec = read("host-api.openapi.yaml");
const specVersion = must(spec, /^info:\s*\n[\s\S]*?^[ \t]+version:\s*([\d.]+)/m, "info.version in the contract");
const specPort = must(spec, /default:\s*"(\d+)"/, "default port in the contract");

const pcVersion = must(read("pc-app/src/Lynk.PC.Core/AppVersionInfo.cs"), /CurrentApiVersion\s*=\s*"([\d.]+)"/, "PC CurrentApiVersion");
const pcPort = must(read("pc-app/src/Lynk.PC.Core/ApiDefaults.cs"), /Port\s*=\s*(\d+)/, "PC default port");
const tvVersion = must(read("tv-app/core/src/main/java/com/lynk/tv/AppInfo.kt"), /API_VERSION\s*=\s*"([\d.]+)"/, "TV API_VERSION");

const problems = [];
if (pcVersion !== specVersion) problems.push(`PC API version ${pcVersion} != contract ${specVersion}`);
if (tvVersion !== specVersion) problems.push(`TV API version ${tvVersion} != contract ${specVersion}`);
if (pcPort !== specPort) problems.push(`PC default port ${pcPort} != contract ${specPort}`);
if (Number(specPort) >= 47984 && Number(specPort) <= 48010) problems.push(`Port ${specPort} overlaps Sunshine's range 47984-48010`);

if (problems.length) {
  for (const p of problems) console.error(p);
  process.exit(1);
}
console.log(`Contract ${specVersion}, port ${specPort}: PC and TV are in sync.`);
