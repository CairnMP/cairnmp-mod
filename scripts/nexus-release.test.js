import test from 'node:test';
import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { githubOutput, nexusRelease, plainText } from './nexus-release.js';

const script = fileURLToPath(new URL('./nexus-release.js', import.meta.url));

const stable = {
  tagName: 'v2.8.0',
  body: '### Fixed\n\n- Rope Team: the rope\n  stops at its coil. (#47, @fakedude2)',
  isPrerelease: false,
  assets: [{ name: 'cairnmp-mod-2.8.0.zip' }, { name: 'cairnmp-mod-2.8.0.zip.sha256' }],
};

function run(release) {
  const directory = mkdtempSync(path.join(tmpdir(), 'nexus-release-'));
  const releasePath = path.join(directory, 'release.json');
  const outputPath = path.join(directory, 'output');
  writeFileSync(releasePath, JSON.stringify(release));
  writeFileSync(outputPath, '');
  return new Promise(resolve => {
    execFile(process.execPath, [script, releasePath, outputPath], (error, stdout, stderr) =>
      resolve({ code: error ? error.code : 0, stdout, stderr, output: readFileSync(outputPath, 'utf8') }));
  });
}

test('the changelog loses its Markdown marks but keeps bullets and credits', () => {
  const notes = [
    '> The protocol goes to **18**:',
    '> every member must update.',
    '',
    '### Changed',
    '',
    '- Read the [managed API guide](https://github.com/CairnMP/docs) and set `Debug.VerboseLogging`.',
    '',
    '',
    '',
    '- Thanks to @Tippy-Tipster (#38).',
  ].join('\r\n');
  assert.equal(plainText(notes), [
    'The protocol goes to 18: every member must update.',
    '',
    'Changed',
    '',
    '- Read the managed API guide and set Debug.VerboseLogging.',
    '',
    '- Thanks to @Tippy-Tipster (#38).',
  ].join('\n'));
});

test('a stable release gives its archive, the version in its name and the changelog', () => {
  assert.deepEqual(nexusRelease(stable), {
    upload: true,
    archive: 'cairnmp-mod-2.8.0.zip',
    version: '2.8.0',
    changelog: 'Fixed\n\n- Rope Team: the rope stops at its coil. (#47, @fakedude2)',
  });
});

test('a republished tag keeps the version of its archive', () => {
  assert.equal(nexusRelease({ ...stable, tagName: 'v2.8.0-r2' }).version, '2.8.0');
});

test('a pre-release is not uploaded', () => {
  assert.deepEqual(nexusRelease({ ...stable, isPrerelease: true }), { upload: false });
});

test('a stable release without the archive fails', () => {
  assert.throws(() => nexusRelease({ ...stable, assets: [{ name: 'notes.txt' }] }), /v2\.8\.0 has no cairnmp-mod/);
});

test('the changelog sits between delimiters it cannot contain', () => {
  const output = githubOutput(nexusRelease(stable));
  const [, delimiter] = /^changelog<<(.+)$/m.exec(output);
  assert.match(delimiter, /^NEXUS_CHANGELOG_[\da-f-]{36}$/);
  assert.ok(output.endsWith(`\n${delimiter}\n`));
  assert.ok(output.includes(`\n- Rope Team: the rope stops at its coil. (#47, @fakedude2)\n${delimiter}\n`));
});

test('the script writes the upload to GITHUB_OUTPUT', async () => {
  const result = await run(stable);
  assert.equal(result.code, 0, result.stderr);
  assert.match(result.output, /^upload=true\narchive=cairnmp-mod-2\.8\.0\.zip\nversion=2\.8\.0\nchangelog<</);
});

test('for a pre-release, the script uploads nothing and says why', async () => {
  const result = await run({ ...stable, tagName: 'v2.7.1', isPrerelease: true });
  assert.equal(result.code, 0, result.stderr);
  assert.equal(result.output, 'upload=false\n');
  assert.match(result.stdout, /^::notice::v2\.7\.1 is a pre-release/);
});

test('without the archive, the script fails the job', async () => {
  const result = await run({ ...stable, assets: [] });
  assert.equal(result.code, 1);
  assert.match(result.stderr, /no cairnmp-mod-<version>\.zip/);
});
