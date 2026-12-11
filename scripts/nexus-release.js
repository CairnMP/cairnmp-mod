import { randomUUID } from 'node:crypto';
import { appendFileSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { unwrap } from './discord-release.js';

// Prepares a published release for Nexus Mods, from the release as GitHub holds it
// (`gh release view --json tagName,body,isPrerelease,assets`). Nexus Mods has no
// pre-release, so a beta stays on the launcher's beta channel and is not uploaded.
// The version comes from the archive name, not from the checkout, so a release
// published before this script existed can still be uploaded by hand.

const ARCHIVE = /^cairnmp-mod-(.+)\.zip$/;

// Nexus Mods shows the changelog as plain text: the Markdown marks and link targets go.
export function plainText(markdown) {
  return unwrap(markdown)
    .split('\n')
    .map(line => line
      .replace(/^>\s?/, '')
      .replace(/^#+\s+/, '')
      .replace(/\[([^\]]*)\]\([^)]*\)/g, '$1')
      .replace(/\*\*|`/g, ''))
    .join('\n')
    .replace(/\n{3,}/g, '\n\n')
    .trim();
}

export function nexusRelease({ tagName, body, isPrerelease, assets }) {
  if (isPrerelease) return { upload: false };
  const archive = assets.map(asset => asset.name).find(name => ARCHIVE.test(name));
  if (!archive) throw new Error(`Release ${tagName} has no cairnmp-mod-<version>.zip archive to upload.`);
  return { upload: true, archive, version: ARCHIVE.exec(archive)[1], changelog: plainText(body) };
}

// GITHUB_OUTPUT format. The changelog spans several lines, so it sits between two
// delimiter lines no release note can contain.
export function githubOutput({ upload, archive, version, changelog }) {
  if (!upload) return 'upload=false\n';
  const delimiter = `NEXUS_CHANGELOG_${randomUUID()}`;
  return `upload=true\narchive=${archive}\nversion=${version}\n` +
    `changelog<<${delimiter}\n${changelog}\n${delimiter}\n`;
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  try {
    const [releasePath, outputPath] = process.argv.slice(2);
    if (!releasePath || !outputPath) throw new Error('Usage: node scripts/nexus-release.js RELEASE.json GITHUB_OUTPUT');
    const release = JSON.parse(readFileSync(releasePath, 'utf8'));
    const info = nexusRelease(release);
    appendFileSync(outputPath, githubOutput(info));
    console.log(info.upload
      ? `Uploading ${info.archive} to Nexus Mods as version ${info.version}.`
      : `::notice::${release.tagName} is a pre-release: Nexus Mods only receives stable releases.`);
  } catch (error) { console.error(error.message); process.exitCode = 1; }
}
