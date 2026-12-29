// Bumps the build part of the product version in ../version.json (3.0.0.0001 → 3.0.0.0002), keeping its digits.
// Major, minor and patch are edited by hand. Frontend and API both read version.json when they are built.
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const file = fileURLToPath(new URL('../../version.json', import.meta.url));
const data = JSON.parse(readFileSync(file, 'utf8'));
const parts = String(data.version).split('.');
if (parts.length !== 4 || !parts.every((p) => /^\d+$/.test(p))) throw new Error(`version.json: expected major.minor.patch.build, got "${data.version}"`);
const build = String(Number(parts[3]) + 1).padStart(parts[3].length, '0');
data.version = [...parts.slice(0, 3), build].join('.');
writeFileSync(file, `{ "version": "${data.version}" }\n`);
console.log(`Version ${data.version}`);
