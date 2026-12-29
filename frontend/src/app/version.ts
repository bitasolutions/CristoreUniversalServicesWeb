import product from '../../../version.json';

/** v3 (the WinForms app was v2). The single source is version.json at the repo root; bump the build with `npm run version:bump`. */
export const APP_VERSION: string = product.version;
