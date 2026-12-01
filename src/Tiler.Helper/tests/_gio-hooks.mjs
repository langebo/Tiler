// Loader hook registered by `_setup.mjs`: `gi://Gio` exists only inside GJS, so map it to the
// stub before `extension.js` is imported.
export function resolve(specifier, context, nextResolve) {
    if (specifier === 'gi://Gio')
        return { url: new URL('./_gio.mjs', import.meta.url).href, shortCircuit: true };
    return nextResolve(specifier, context);
}
