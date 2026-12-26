// Copies APP_NAME and APP_VERSION (src/app/app-info.ts) into the files that can't import them.
import { existsSync, readFileSync, writeFileSync } from 'node:fs';

const root = new URL('../', import.meta.url);
const read = (path) => readFileSync(new URL(path, root), 'utf8');
const writeIfChanged = (path, text) => {
  if (read(path) !== text) writeFileSync(new URL(path, root), text);
};

const name = /APP_NAME = '([^']+)'/.exec(read('src/app/app-info.ts'))?.[1];
if (!name) throw new Error('APP_NAME was not found in src/app/app-info.ts.');

const html = name.replace(/&/g, '&amp;').replace(/</g, '&lt;');
writeIfChanged('src/index.html', read('src/index.html').replace(/<title>.*?<\/title>/, () => `<title>${html}</title>`));

const manifest = JSON.parse(read('public/manifest.webmanifest'));
writeIfChanged(
  'public/manifest.webmanifest',
  JSON.stringify({ ...manifest, name, short_name: name }, null, 2) + '\n',
);

const version = /APP_VERSION = '([^']+)'/.exec(read('src/app/app-info.ts'))?.[1];
if (!version) throw new Error('APP_VERSION was not found in src/app/app-info.ts.');
writeIfChanged('package.json', read('package.json').replace(/"version": "[^"]*"/, `"version": "${version}"`));
writeIfChanged('package-lock.json', read('package-lock.json').replace(/("name": "bragadesk-pwa",\s+"version": ")[^"]*/g, (_, start) => start + version));
const props = '../../Directory.Build.props';
if (existsSync(new URL(props, root))) writeIfChanged(props, read(props).replace(/<Version>.*?<\/Version>/, `<Version>${version}</Version>`));

const readme = '../../README.md';
if (existsSync(new URL(readme, root))) writeIfChanged(readme, read(readme).replace(/^# .*/, () => `# ${name}`));
