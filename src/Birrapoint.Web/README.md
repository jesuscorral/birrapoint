# Birrapoint

This project was generated using [Angular CLI](https://github.com/angular/angular-cli) version 20.3.31.

## Development server

To start a local development server, run:

```bash
ng serve
```

Once the server is running, open your browser and navigate to `http://localhost:4200/`. The application will automatically reload whenever you modify any of the source files.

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

## Running unit tests

Unit tests run with [Jest](https://jestjs.io) (via `jest-preset-angular`). Karma has been removed. To execute them, run:

```bash
npm test
```

## Running end-to-end tests

End-to-end tests run with [Playwright](https://playwright.dev) and live under `e2e/`, including the accessibility gate in `e2e/a11y/` (powered by `@axe-core/playwright`). To execute them, run:

```bash
npm run e2e:stack              # starts the Aspire stack if nothing answers on :4200, stops it afterwards
npm run e2e:smoke              # only the @smoke subset
npm run e2e:stack -- us5       # Playwright arguments pass through
npm run e2e                    # needs a stack that is already running
```

## Linting and formatting

Lint with ESLint and format with Prettier:

```bash
npm run lint
npm run format:check   # verify formatting
npm run format         # apply formatting
```

## Additional Resources

For more information on using the Angular CLI, including detailed command references, visit the [Angular CLI Overview and Command Reference](https://angular.dev/tools/cli) page.
