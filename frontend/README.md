# Frontend

This project was generated using [Angular CLI](https://github.com/angular/angular-cli) version 22.3.2.

## Development server

To start a local development server, run:

```bash
ng serve
```

Open `https://localhost:4200/`. HTTPS and `proxy.conf.json` are configured as defaults in `angular.json`, so both `ng serve` and `npm start` forward `/api` to `https://localhost:7115`. Login requires this proxy and HTTPS for secure cookies. Start the API using the instructions in `../docs/local-development.md`.

## Code scaffolding

Angular CLI includes powerful code scaffolding tools. To generate a new component, run:

```bash
ng generate component component-name
```

For a complete list of available schematics (such as `components`, `directives`, or `pipes`), run:

```bash
ng generate --help
```

## Building

To build the project run:

```bash
ng build
```

This will compile your project and store the build artifacts in the `dist/` directory. By default, the production build optimizes your application for performance and speed.

## Running end-to-end tests

For end-to-end (e2e) testing, run:

```bash
npm run e2e
```

Playwright runs against the local HTTPS frontend/API using Microsoft Edge. See `../docs/local-development.md` for test credentials and database isolation requirements.

## Additional Resources

For more information on using the Angular CLI, including detailed command references, visit the [Angular CLI Overview and Command Reference](https://angular.dev/tools/cli) page.
