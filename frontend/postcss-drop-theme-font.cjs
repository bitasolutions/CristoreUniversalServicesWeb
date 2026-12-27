/**
 * Syncfusion's theme base.css starts with an @import of the Inter font from Google Fonts. Imported into
 * `@layer syncfusion`, that @import ends up nested, which the build warns about ("@import is only valid at the
 * top level") and browsers ignore. The app sets Syncfusion to its own font, so the import is dropped here
 * (it also avoids an outside font request). Runs after @tailwindcss/postcss (see .postcssrc.json).
 */
const plugin = () => ({
  postcssPlugin: 'drop-theme-font',
  OnceExit(root) {
    root.walkAtRules('import', rule => {
      if (/fonts\.googleapis\.com/i.test(rule.params)) rule.remove();
    });
  },
});
plugin.postcss = true;
module.exports = plugin;
