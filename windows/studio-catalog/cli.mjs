import { createCatalog } from './catalog.mjs';

const customRoots = [];
const steamRoots = [];
for (let i = 2; i < process.argv.length; i += 1) {
  const argument = process.argv[i];
  if ((argument === '--custom-root' || argument === '--steam-root') && process.argv[i + 1]) {
    (argument === '--custom-root' ? customRoots : steamRoots).push(process.argv[++i]);
  } else {
    console.error('Usage: node cli.mjs [--custom-root absolute-path] [--steam-root absolute-path]');
    process.exit(2);
  }
}
const catalog = await createCatalog({ steamRoots, customRoots });
console.log(JSON.stringify({ version: 1, items: catalog.snapshot() }, null, 2));
