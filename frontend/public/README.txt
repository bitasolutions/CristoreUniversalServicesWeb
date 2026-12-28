Cristore Services - app icon and favicon

Where the files go in the Angular project
  src/favicon.ico                         favicon.ico
  src/manifest.webmanifest                manifest.webmanifest
  src/assets/icons/                       favicon.svg, apple-touch-icon.png,
                                          icon-192.png, icon-512.png, icon-maskable-512.png
  (icon.svg is the master artwork; keep it with the design files)

Add to the <head> of src/index.html
  <link rel="icon" href="favicon.ico" sizes="48x48">
  <link rel="icon" href="assets/icons/favicon.svg" type="image/svg+xml">
  <link rel="apple-touch-icon" href="assets/icons/apple-touch-icon.png">
  <link rel="manifest" href="manifest.webmanifest">
  <meta name="theme-color" content="#0f2a44">
  <title>Cristore Services</title>

In angular.json, make sure "src/manifest.webmanifest" is listed under "assets"
(next to "src/favicon.ico" and "src/assets") so it is copied into the build.

Colours: tile #0f2a44 (top-bar navy), ring #ffffff, house #60a5fa (blue-400).
