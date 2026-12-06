# Aegis console: shared components

The reusable building blocks under `src/app/shared/`. Each is a standalone OnPush component (or directive) with signal inputs, so you import it directly into a feature component's `imports`. For tokens and the rules behind them, see [DESIGN.md](DESIGN.md).

| Component | Selector | File |
|---|---|---|
| [Button](#button) | `button[aegButton]`, `a[aegButton]` | `ui/button.ts` |
| [Card](#card) | `aeg-card` | `ui/card.ts` |
| [Page header](#page-header) | `aeg-page-header` | `ui/page-header.ts` |
| [Metric tile](#metric-tile) | `aeg-metric-tile` | `ui/metric-tile.ts` |
| [Status badge](#status-badge) | `aeg-status-badge` | `ui/status-badge.ts` |
| [Callout](#callout) | `aeg-callout` | `ui/callout.ts` |
| [Unavailable](#unavailable) | `aeg-unavailable` | `ui/unavailable.ts` |
| [Loading, empty, error states](#loading-empty-and-error-states) | `aeg-loading-state`, `aeg-empty-state`, `aeg-error-state` | `ui/states.ts` |
| [Segmented control](#segmented-control) | `aeg-segmented-control` | `ui/segmented-control.ts` |
| [Table sorting](#table-sorting) | `TableSort`, `aeg-sort-header` | `ui/table-sort.ts` |
| [Pagination](#pagination) | `aeg-pagination` | `ui/pagination.ts` |
| [Timestamp](#timestamp) | `aeg-timestamp` | `ui/timestamp.ts` |
| [Copy button](#copy-button) | `aeg-copy-button` | `ui/copy-button.ts` |
| [Chart](#chart) | `aeg-chart` | `charts/chart.ts` |
| [Overlays](#overlays-drawers-modals-confirm) | `Overlays`, `aeg-drawer-layout`, `aeg-modal-layout` | `overlay/` |

Supporting modules: `ui/icons.ts` (the `Icons` map), `ui/format.ts` (formatters), `charts/chart-options.ts` (option builders), `charts/chart-theme.ts` (palette).

---

## Button

A directive on native `<button>` and `<a>`, so keyboard handling and semantics stay native.

| Input | Type | Default |
|---|---|---|
| `variant` | `'primary' \| 'secondary' \| 'ghost' \| 'danger' \| 'danger-ghost'` | `'secondary'` |
| `size` | `'sm' \| 'md'` | `'md'` (36px; `sm` is 32px) |
| `iconOnly` | `boolean` | `false` (square button) |

```html
<button aegButton variant="primary" (click)="create()">
  <svg [lucideIcon]="icons.add" [size]="16" aria-hidden="true"></svg>
  Create key
</button>
<button aegButton variant="ghost" size="sm" [iconOnly]="true" aria-label="Refresh">…</button>
```

**Variants:**
- **primary:** use at most one per section.
- **danger:** solid; use it to confirm a destructive action.
- **danger-ghost:** a quiet destructive action in a table row, such as Revoke.

**Accessibility:** icon-only buttons need an `aria-label`.

## Card

A bordered panel on the `surface` color. Do not nest cards.

| Input | Type | Default | |
|---|---|---|---|
| `heading` | `string \| null` | `null` | card title |
| `description` | `string \| null` | `null` | one line under the title; state chart units here |
| `compact` | `boolean` | `false` | 12px padding instead of 16px |
| `flush` | `boolean` | `false` | no body padding, for edge-to-edge tables |

Header actions go in an element with the `card-actions` attribute.

```html
<aeg-card heading="Recent blocked requests" [flush]="true">
  <a card-actions class="aeg-link text-secondary" routerLink="/security/events">View all</a>
  <table class="aeg-table">…</table>
</aeg-card>
```

## Page header

The page `<h1>`, a one-line purpose, and page-level actions projected on the right. Use exactly one per page.

| Input | Type |
|---|---|
| `heading` | `string` (required) |
| `description` | `string \| null` |

```html
<aeg-page-header heading="API Keys" description="Credentials that applications use to call the gateway.">
  <button aegButton variant="primary">Create key</button>
</aeg-page-header>
```

## Metric tile

One headline number with the window it covers. `caption` is required on purpose: a metric never appears without its range.

| Input | Type | Default | |
|---|---|---|---|
| `label` | `string` | required | |
| `value` | `string` | required | pre-formatted, e.g. `formatInt(n)` |
| `caption` | `string` | required | e.g. "Last 24 hours" |
| `unit` | `string \| null` | `null` | |
| `detail` | `string \| null` | `null` | secondary line, colored by `tone` |
| `tone` | `Tone` | `'neutral'` | |
| `icon` | `LucideIcon \| null` | `null` | |
| `loading` | `boolean` | `false` | skeleton instead of the value |
| `link` / `linkParams` | `string` / `Record<string,string>` | `null` | turns the tile into a link to a filtered view |

```html
<aeg-metric-tile label="Blocked" [value]="blocked()" caption="Last 24 hours"
  tone="danger" [icon]="icons.blocked" detail="2.1% of requests"
  link="/security/events" [linkParams]="{ decision: 'blocked' }" />
```

## Status badge

An icon and a label on a tinted background. States are defined in `STATUS_SPECS`; to add one, extend `StatusKind` and `STATUS_SPECS` together.

| Input | Type | |
|---|---|---|
| `status` | `StatusKind` (required) | e.g. `'blocked'`, `'degraded'`, `'revoked'` |
| `label` | `string \| null` | overrides the default label |
| `srPrefix` | `string \| null` | context for screen readers: "Decision: Blocked" |

```html
<aeg-status-badge [status]="event.decision" srPrefix="Decision" />
```

`TONE_CLASSES` and the `Tone` type (`success | warning | danger | info | neutral`) are exported for reuse elsewhere.

## Callout

An inline notice with an icon. A `danger` callout gets `role="alert"`. Links in the projected content are styled automatically.

| Input | Type | Default |
|---|---|---|
| `tone` | `Tone` | `'info'` |
| `heading` | `string \| null` | `null` |

```html
<aeg-callout tone="warning" heading="Showing the most recent 1,000 events">
  Older events in this range are not counted.
</aeg-callout>
```

## Unavailable

Takes the place of a feature that is not in the edition or not exposed by the API. Use it instead of disabled or fake controls.

| Input | Type | Default |
|---|---|---|
| `heading` | `string` | required |
| `reason` | `string` | required |
| `icon` | `LucideIcon` | `Icons.lock` |

```html
<aeg-unavailable heading="Route editing is not available"
  reason="The control-plane API does not expose routing configuration yet." />
```

## Loading, empty and error states

| Component | Inputs | Notes |
|---|---|---|
| `aeg-loading-state` | `rows = 5`, `label = 'Loading…'`, `padded = true` | skeleton rows with `role="status"` |
| `aeg-empty-state` | `heading` (required), `description`, `icon = Icons.empty` | actions are projected |
| `aeg-error-state` | `error: unknown` (required), output `retry` | maps any error through `toApiProblem` and shows title, message and code. Shows a lock icon and no retry for 401 and 403; no retry for 404. |

The usual pattern with an `rxResource`:

```html
@if (keys.error()) {
  <aeg-error-state [error]="keys.error()" (retry)="keys.reload()" />
} @else if (keys.isLoading() && !keys.hasValue()) {
  <aeg-loading-state />
} @else if (rows().length === 0) {
  <aeg-empty-state heading="No API keys" description="Create a key to let an application call the gateway." />
} @else { … }
```

## Segmented control

A small single-choice switch, used for time ranges. `value` is a two-way `model`.

| Input | Type |
|---|---|
| `options` | `readonly SegmentOption<T>[]` (`{ value, label, ariaLabel? }`) |
| `value` | `model<T>` (required) |
| `ariaLabel` | `string` (required, names the group) |

```html
<aeg-segmented-control [options]="rangeOptions" [(value)]="rangeKey" ariaLabel="Time range" />
```

The selected option is marked with `aria-pressed`. Give terse labels an `ariaLabel`, for example "24h" becomes "Last 24 hours".

## Table sorting

`TableSort<T, K>` is a plain class holding the sort state as signals. `SortHeader` is the header button.

```ts
protected readonly sort = new TableSort<KeyRow, 'name' | 'created' | 'requests'>(
  { name: (r) => r.name, created: (r) => r.createdAt.getTime(), requests: (r) => r.requests },
  'created',          // initial column
  'desc',             // initial direction
);
protected readonly sorted = computed(() => this.sort.apply(this.rows()));
```

```html
<th scope="col" [attr.aria-sort]="sort.ariaSort('name')">
  <aeg-sort-header [sort]="sort" column="name" label="Name" />
</th>
```

Clicking a new column sorts ascending first. Null values always sort last.

## Pagination

Shows "1–25 of 312" with previous and next buttons. `page` is zero-based and two-way.

| Input | Type | Default |
|---|---|---|
| `page` | `model<number>` | required |
| `total` | `number` | required |
| `pageSize` | `number` | `25` |

```html
<aeg-pagination [(page)]="page" [total]="filtered().length" />
```

Reset the page when filters change, for example with a `linkedSignal`.

## Timestamp

A `<time>` element showing local time with tabular numerals. The tooltip shows the exact ISO instant. Empty values render as "—".

| Input | Type | Default |
|---|---|---|
| `value` | `Date \| string \| null \| undefined` | required |
| `format` | `'datetime' \| 'date' \| 'relative'` | `'datetime'` |

## Copy button

A small icon button that copies an identifier and announces "Copied …". It stops click propagation, so it is safe inside clickable rows.

| Input | Type | Default |
|---|---|---|
| `value` | `string` | required |
| `label` | `string` | `'value'`, used in the accessible name "Copy request ID" |

Use it only for identifiers (request IDs, key prefixes, hashes), never for secrets.

## Chart

A host for Apache ECharts. It initializes after render, resizes with its container and disposes itself on destroy. A new `option` replaces the previous one (`notMerge`).

| Input | Type | Default |
|---|---|---|
| `option` | `EChartsCoreOption` | required |
| `ariaLabel` | `string` | required: a text summary of what the chart shows |
| `height` | `number` (px) | `240` |

Build options with the helpers in `chart-options.ts` and the theme palette, so charts follow the theme:

```ts
private readonly chartTheme = inject(ChartTheme);
protected readonly volume = computed(() =>
  requestVolumeOption(this.chartTheme.palette(), this.summary().buckets, this.range().bucketLabel));
```

| Builder | Chart |
|---|---|
| `requestVolumeOption(p, buckets, bucketLabel)` | a single line of requests over time |
| `decisionStackOption(p, buckets, bucketLabel)` | stacked bars of Allowed, Redacted, Blocked and Failed (fixed order; Blocked hatched) |
| `rankedBarOption(p, rows, unit)` | horizontal ranked bars with value labels. The axis is hidden, so state the unit in the card description. |
| `latencyPercentileOption(p, rows)` | p50, p95 and p99 per group, as one hue from light to dark |

To add a new chart type, register its ECharts modules in the `use([...])` call in `chart.ts`.

## Overlays: drawers, modals, confirm

The `Overlays` service wraps the CDK Dialog. Every overlay traps focus, closes on Escape, restores focus to the trigger and is labelled by its title.

```ts
private readonly overlays = inject(Overlays);

open(event: GatewayEvent) {
  this.overlays.drawer(EventDetailDrawer, event);           // right edge, 560px
}
create() {
  this.overlays.modal(CreateKeyModal, null).closed.subscribe(() => this.keys.reload()); // centered, 480px
}
revoke(key: ApiKey) {
  this.overlays.confirm({
    title: `Revoke ${key.name}?`,
    message: 'Applications using this key will start receiving 401 responses.',
    consequences: ['This cannot be undone.'],
    confirmLabel: 'Revoke key',
    tone: 'danger',
  }).subscribe((ok) => ok && this.doRevoke(key));
}
```

The content component reads its data with `inject(DIALOG_DATA)` and wraps its template in one of the layouts:

| Layout | Inputs | Slots |
|---|---|---|
| `aeg-drawer-layout` | `heading` (required), `subheading` | default body, `[panel-meta]` (badges under the title), `[panel-footer]` |
| `aeg-modal-layout` | `heading` (required), `description` | default body, `[panel-footer]` (actions, right-aligned) |

```html
<aeg-drawer-layout [heading]="event.eventType" [subheading]="event.application">
  <aeg-status-badge panel-meta [status]="event.decision" />
  …
</aeg-drawer-layout>
```

## CSS classes

Classes for elements that don't need a component. They are defined in `src/styles.css`.

| Class | Use |
|---|---|
| `.aeg-input` | text input, `select` and `textarea` |
| `.aeg-label`, `.aeg-hint`, `.aeg-error-text` | form label (above the field), helper text, validation message |
| `.aeg-link` | inline text link |
| `.aeg-mono` | identifiers in monospace |
| `.aeg-table` | data table with a sticky header and row dividers. Add `.is-interactive` to clickable rows and `.is-selected` to the selected row. |
| `.num` | tabular numerals |

## Formatters (`ui/format.ts`)

| Function | Output |
|---|---|
| `formatInt(n)` | `1,234` |
| `formatDuration(ms)` | `840 ms`, `2.35 s` |
| `formatDateTime(d)` / `formatDate(d)` | `Dec 6, 14:02:11` / `Dec 6, 2026` |
| `formatRelative(d)` | `5 min. ago`, `just now` |
| `shortHash(hex)` | first 12 characters |

Every formatter returns "—" for null or undefined.
