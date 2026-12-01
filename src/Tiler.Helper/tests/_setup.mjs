// Import this before `../extension.js`: the hook has to be registered while the module graph is
// still being resolved.
import { register } from 'node:module';

register('./_gio-hooks.mjs', import.meta.url);
