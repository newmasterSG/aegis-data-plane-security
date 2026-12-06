# Aegis console: design system as implemented

The product spec is [`../DESIGN.md`](../DESIGN.md). This file records how the console implements it: the tokens, the rules the code follows and where each lives. When the two disagree, the spec wins and this file should be fixed. For the components themselves, see [COMPONENTS.md](COMPONENTS.md).

## Principles

1. **Tokens only.** Every color comes from a CSS variable in `src/styles.css`. Components use Tailwind utilities generated from those variables (`bg-surface`, `text-fg-muted`, `text-danger-fg`) and never raw hex.
2. **Status is never color alone.** Every state has an icon and a text label (`StatusBadge`, `Callout`). Chart series also have a legend, tooltips and a fixed order, and the Blocked series is hatched.
3. **No secrets on screen.** Prompts, responses and key material are never rendered. Events show finding types and counts. A new API key is shown once, at creation. The bearer token is masked.
4. **Nothing pretends to work.** A capability the edition or the API does not provide is shown with `<aeg-unavailable>` and a reason, never as a control that does nothing.
5. **Every number has its window.** A metric always states the time range it covers. When data is truncated (the audit API caps at 1,000 events), the screen says so.

## Theming

Dark is the default. Light mode is set by `data-theme="light"` on `<html>` (`ThemeService` sets it synchronously, so there is no flash). Light mode is its own palette, not an inversion: semantic text shades are darker so badges keep WCAG AA contrast on white.

Tailwind's `light:` variant targets light mode when a one-off override is needed. Prefer a token.

## Color tokens

Variables are named `--aeg-*`; the Tailwind name is the part after the prefix.

| Token | Dark | Light | Use |
|---|---|---|---|
| `background` | `#101318` | `#F5F7FA` | page background, inputs |
| `surface` | `#191F28` | `#FFFFFF` | cards, sidebar, tables |
| `surface-elevated` | `#222A35` | `#FFFFFF` | drawers, modals, tooltips, selected segment |
| `surface-hover` | `#1F2631` | `#F0F3F7` | row and button hover |
| `border` | `#303946` | `#DCE1E8` | card and control borders |
| `border-subtle` | `#252D38` | `#E8ECF1` | row dividers, skeletons |
| `fg` | `#DCE3ED` | `#151B24` | primary text |
| `fg-muted` | `#929EAE` | `#586374` | secondary text, labels |
| `fg-subtle` | `#6B7686` | `#7B8594` | placeholders, disabled, decorative icons |
| `accent` | `#3984F7` | `#1F6FEB` | primary buttons, links, selection |
| `focus` | `#6AA3FA` | `#1F6FEB` | focus ring |

Semantic colors come in three forms. The base (`success`, `warning`, `danger`, `info`) is for solid fills. `-fg` is for text and icons. `-tint` is a 10–16% fill behind `-fg` text. `neutral-tint` pairs with `fg-muted`.

| Meaning | Base | `-fg` dark | `-fg` light |
|---|---|---|---|
| success | `#22C55E` | `#4ADE80` | `#15803D` |
| warning | `#EAAA35` | `#F0BF63` | `#A16207` |
| danger | `#EF4444` | `#F87171` | `#B91C1C` |
| info | `#3984F7` | `#7AAEFA` | `#1D5FC9` |

## Typography

Inter Variable for UI and JetBrains Mono Variable for identifiers. Both are self-hosted through `@fontsource-variable` and listed in `angular.json`, not imported from a CDN.

| Utility | Size / line height | Use |
|---|---|---|
| `text-page-title` | 24 / 32, semibold | one per page, in `PageHeader` |
| `text-section-title` | 18 / 26, semibold | drawer and modal titles |
| `text-body` | 14 / 20 | default text, card titles (semibold) |
| `text-secondary` | 13 / 18 | tables, descriptions, controls |
| `text-meta` | 12 / 16 | badges, table headers, captions |

- **Numbers:** add `.num` (tabular numerals) to metrics, counts, timestamps and pagination.
- **Identifiers:** `.aeg-mono` (12px mono) for request IDs, key prefixes, hashes and codes.

## Layout

| Element | Size |
|---|---|
| Sidebar | 248px (`w-sidebar`), 64px collapsed (`w-sidebar-collapsed`) |
| Top bar | 56px (`h-topbar`) |
| Content | max 1600px, padding 16px (mobile) and 24px (≥768px) |
| Radius | 6px controls (`rounded-control`), 8px cards (`rounded-card`) |

Breakpoints, set in `layout/shell.ts`:

- **≥1280px:** expanded sidebar. The user can collapse it, and the choice is saved in localStorage.
- **768–1279px:** collapsed sidebar with icons only.
- **<768px:** no sidebar. A menu button opens it as a drawer that traps focus.

Spacing follows the Tailwind 4px scale. Cards are 16px inside (12px when `compact`) and grids use `gap-4`. Cards have a 1px border and no shadow, and are never nested.

## Surfaces and elevation

There are no shadows. Depth comes from surface steps: `background` → `surface` → `surface-elevated`. Overlays sit on `surface-elevated` above a backdrop (`--aeg-backdrop`).

- **Drawers** slide in from the right, 560px by default. Use them for details in context, such as an event or a policy version.
- **Modals** are centered, 480px by default (confirm dialogs are 440px). Use them for focused actions: create a key, activate a policy, confirm.

## Status vocabulary

All statuses are defined once in `STATUS_SPECS` (`shared/ui/status-badge.ts`). Add a new state there, not inline.

| Group | States (tone) |
|---|---|
| Gateway decisions | Allowed (success), Redacted (warning), Blocked (danger), Failed (danger) |
| Health | Healthy, Degraded, Offline |
| Severity | Critical, High (danger), Medium (warning), Low (info), Info (neutral) |
| Lifecycle | Active, Draft, Archived, Revoked, Expired, Expiring soon, Enabled, Disabled, Not licensed |

## Icons

Use Lucide icons through the `Icons` map in `shared/ui/icons.ts`, chosen by meaning (`Icons.blocked`, `Icons.apiKeys`). Never import from `@lucide/angular` directly, so each concept always gets the same icon.

- **Sizes:** navigation 18, inline 16, badges 12, empty states 32 with stroke 1.5.
- **Accessibility:** decorative icons get `aria-hidden="true"`; icon-only buttons need an `aria-label`.

## Charts

ECharts is tree-shaken (line, bar, grid, tooltip, legend, canvas) and loads only with the screens that use it. Charts follow the data-viz rules:

- **Palette:** colors are read from `--aeg-chart-*` tokens at runtime (`ChartTheme`), and each theme has its own validated steps.
  - Dark: allowed `#16A34A`, redacted `#EAAA35`, blocked `#EF4444`.
  - Light: allowed `#15803D`, redacted `#CA8A04`, blocked `#DC2626`.
  - Failed uses `fg-subtle`. Single-series charts use `chart-primary`.
- **Axes:** one y-axis only, with the unit in the axis name (`requests / hour`, `latency, ms`). The grid is recessive.
- **Marks:** 2px lines and thin bars. Stacked segments have a 1px border in the surface color. Bar ends are rounded at 4px.
- **Decision stacks:** always ordered Allowed, Redacted, Blocked, Failed from bottom to top. Blocked carries a hatch pattern.
- **Legend and tooltip:** a legend whenever there are two or more series; a tooltip on every chart.
- **Accessibility:** the canvas has `role="img"` and a text `ariaLabel`. The same figures always appear as text nearby, in tiles, tables or tooltips.

## Motion

Motion is short and functional: 150ms color transitions, a 200ms drawer slide and a 150ms modal fade. The `prefers-reduced-motion` setting disables CSS animation globally and turns off chart animation.

## Accessibility checklist

- **Keyboard:** a skip link goes to `#main`. Focus rings are visible (2px `focus` outline with 2px offset). Every control is a native `<button>`, `<a>` or `<input>`.
- **Dialogs:** CDK dialogs trap focus, close on Escape and return focus to the trigger. Each is labelled by its visible title.
- **Live regions:** loading states use `role="status"`; errors and danger callouts use `role="alert"`. Copy actions are announced.
- **Tables:** have a `<caption>` (it can be `sr-only`). Column headers use `scope="col"`, and sortable ones set `aria-sort`.
- **Contrast:** text meets WCAG AA in both themes.
