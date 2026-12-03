# BirraPoint Keycloak login theme

**Bottle and copper** ("Botella y cobre"): login and register theme for Keycloak. The theme lives in
`infra/keycloak/themes/birrapoint/` and the production image copies the whole folder
(`infra/keycloak/Dockerfile`). Design tokens are shared with the PWA: see [`design-system.md`](design-system.md).

## Structure

```text
infra/keycloak/themes/birrapoint/
└── login/
    ├── template.ftl                # Master layout (brand panel + form)
    ├── login.ftl                   # Login form
    ├── login-reset-password.ftl    # Password reset request
    ├── login-update-password.ftl   # Password update (required action)
    ├── register.ftl                # Registration form
    ├── error.ftl                   # Error page
    ├── theme.properties            # Theme configuration
    ├── messages/                   # messages_es.properties, messages_en.properties
    └── resources/
        └── css/
            └── style.css           # Styles (bottle and copper)
```

## Features

- **Split layout**: brand panel (green-600, Fraunces) + form panel (white).
- **Bottle and copper palette**: glass green + brewery copper + bone neutrals.
- **Accessibility**: WCAG 2.1 AA (contrast, focus ring, aria-labels).
- **Responsive**: desktop (grid 1.05fr 1fr) to mobile (1fr, brand panel hidden).
- **FreeMarker templates**: wired to Keycloak variables (`url.*`, `message.*`, etc.).

## Installation

1. **Ship the theme**: the local Aspire stack bind-mounts `infra/keycloak/themes/birrapoint` (AppHost), and the
   cloud image copies it (`infra/keycloak/Dockerfile`).
2. **Update the realm** in `infra/keycloak/birrapoint-realm.json`:

   ```json
   {
     "loginTheme": "birrapoint",
     "accountTheme": "birrapoint",
     "registrationAllowed": true
   }
   ```

3. **Restart Keycloak**.
4. **Check** at `http://localhost:8081/realms/birrapoint/account/` that the theme loads.

## FreeMarker templates

### `login.ftl`

Login form with:

- Email/username field
- Password field + show/hide toggle
- Remember me checkbox
- Forgot password link
- Link to registration

Keycloak variables used:

- `url.loginAction`: POST action
- `url.loginResetCredentialsUrl`: password reset link
- `url.registrationUrl`: sign-up link
- `message.*`: i18n strings
- `login.username`, `login.rememberMe`: form state

### `register.ftl`

Registration form with:

- First/last name
- Email
- Password + password confirmation + strength meter
- Accept terms checkbox

Variables:

- `url.registrationAction`: POST action
- `url.loginUrl`: back to login link
- `register.formData.*`: prefilled data
- `_csrf.parameterName`, `_csrf.token`: CSRF protection

### `error.ftl`

Error page with:

- Icon (error circle)
- Message summary + detail
- Back to login button

### `template.ftl`

`registrationLayout` macro that the templates above extend. It handles:

- HTML structure (doctype, meta, fonts)
- Brand panel (bubbles, logo, tagline)
- Form panel container
- Message rendering (alerts)

## Customization

### Colors

Edit the CSS variables in `resources/css/style.css`:

```css
:root {
  --color-bp-verde-600: #0b3b2e;  /* Brand panel */
  --color-bp-cobre-500: #b85c33;  /* Primary buttons */
}
```

### JavaScript

The templates include inline JS for:

- Password visibility toggle
- Password strength meter
- CSRF token handling

It is all vanilla (no jQuery).

## Messages (i18n)

Keycloak translates with `messages_XX.properties` files in `login/messages/`.

### Available languages

- `messages_es.properties`: Spanish
- `messages_en.properties`: English (complementary)

### Adding a custom key

1. Create or edit `themes/birrapoint/login/messages/messages_es.properties`.
2. Add `key=value`.
3. Reference it with `${msg("key")}`.

```properties
doForgotPassword=¿Olvidaste la contraseña?
acceptTerms=Acepto términos
```

### Adding a language

1. Create `messages_XX.properties`, where `XX` is the ISO 639-1 language code (for example `fr`, `de`, `it`).
2. Copy the keys from `messages_es.properties` and translate the values.
3. Restart Keycloak.

Example, `messages_de.properties` for German:

```properties
doLogIn=Anmelden
username=Benutzername
email=E-Mail-Adresse
password=Passwort
# ... remaining keys
```

### Available keys

**Login**

- `doLogIn`: submit button
- `username`: username label
- `usernameOrEmail`: alternative label
- `email`: email label
- `password`: password label
- `rememberMe`: remember-me label
- `doForgotPassword`: reset link
- `noAccount`: "Don't have an account?" text
- `doRegister`: registration call to action

**Registration**

- `firstName`: label
- `lastName`: label
- `emailHint`: email hint
- `passwordHint`: password requirements
- `passwordConfirm`: confirmation label
- `passwordStrengthWeak/Fair/Good/Strong`: strength meter
- `acceptTerms`: checkbox label
- `termsText`: terms link
- `privacyText`: privacy link
- `alreadyHaveAccount`: "Already have an account?" text

**Errors**

- `errorPageExpiredTitle`: error page title
- `errorPageExpiredMessage`: error message
- `invalidEmailMessage`: invalid email
- `passwordMinLength`: password too short
- `passwordPatternError`: requirements not met
- `passwordNotMatch`: passwords differ
- `usernameExistsMessage`: user exists
- `emailExistsMessage`: email exists

**Required actions**

Keycloak triggers these when the user must complete an action:

- `requiredAction.UPDATE_PASSWORD`: change password
- `requiredAction.VERIFY_EMAIL`: verify email
- `requiredAction.UPDATE_PROFILE`: update profile
- `requiredAction.CONFIGURE_TOTP`: 2FA

### Spanish as the default language

In `infra/keycloak/birrapoint-realm.json`, add:

```json
{
  "realm": "birrapoint",
  "defaultLocale": "es",
  "internationalizationEnabled": true,
  "supportedLocales": ["es", "en"]
}
```

Keycloak then uses Spanish when:

1. the browser's `Accept-Language` header is `es`, and
2. the user has not chosen a language explicitly.

### Notes

- Keycloak controls the supported languages: without a `messages_XX.properties` file it falls back to the default
  (`messages.properties` or `messages_en.properties`).
- Standard Keycloak keys (for example `requiredAction.UPDATE_PASSWORD`) have built-in translations in the parent
  `keycloak` theme.
- Custom keys (for example `passwordStrengthWeak`) are defined by us and go in the message files.

### Sync with the frontend

The Angular frontend has its own UI strings. To keep both consistent:

1. Use the same colors, typography and icons.
2. Translate product terms the same way:
   - "organizer" → "organizador/a"
   - "competition" → "competición"
   - "judge" → "juez/a"
   - "beer entry" → "inscripción cervecera"
   - "blind code" → "código a ciegas"

See `src/Birrapoint.Web/src/i18n/` if it exists (not implemented in the MVP).

## Testing

### Local

```bash
# The Aspire AppHost mounts the theme automatically
dotnet run --project src/Aspire/BirraPoint.AppHost

# Login: http://localhost:8081/realms/birrapoint/account/
# Debug: the Keycloak logs show FreeMarker parsing errors
```

### Browsers

- Chrome/Firefox: login and registration, password toggle, form validation
- Mobile: responsive layout, inputs do not zoom
- Accessibility: axe-core must pass WCAG AA

## Troubleshooting

**Problem**: the theme does not load (the default Keycloak theme still shows).

**Solution**:

1. Check that the folder is at `$KEYCLOAK_HOME/themes/birrapoint/login/`.
2. Check that `theme.properties` exists.
3. Restart Keycloak.
4. Clear the browser cache.

**Problem**: FreeMarker error in the logs.

**Solution**: review the FreeMarker syntax in the `.ftl` files (it is not HTML):

- `${var}` for variables
- `<#if condition>` for conditionals
- `<#list items as item>` for loops
- No `endif` or `endfor`: use `</#if>` and `</#list>`

## Related

- `infra/keycloak/birrapoint-realm.json`: realm configuration (`registrationAllowed`, themes, etc.)
- `src/Birrapoint.Web/src/styles.css`: Tailwind v4 with the same tokens (keep them in sync)
- [`../deployment/keycloak-admin.md`](../deployment/keycloak-admin.md): production administration of the realm
