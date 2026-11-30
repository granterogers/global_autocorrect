# UI style: calm Fluent settings

Drop this file into any project and build the interface to it. It reproduces the look of Global Autocorrect's settings window: Windows 11 Settings in spirit, with one blue accent, quiet neutrals, a left navigation rail and one card per setting, each with a plain-English caption. Works in any stack; starters for CSS, Tailwind, WPF and WinUI are at the end.

**For an AI assistant reading this:** use these values exactly, use only the tokens below (never a raw colour in a component), and follow the writing rules for every label.

## 1. Principles

1. **Quiet by default, blue for meaning.** Neutral surfaces and text; the accent only for what is on, selected or actionable.
2. **One setting = one card.** Icon, title, one-line caption on the left; the control on the right.
3. **Words do half the work.** Every title says what happens; every caption is one plain sentence.
4. **Changes apply at once.** No Save or Apply buttons on settings pages.
5. **Light and dark follow the operating system**, live.

## 2. Colour tokens

| Token | Light | Dark | Use |
|---|---|---|---|
| `accent` | `#1F6FEB` | `#1F6FEB` | On toggles, primary buttons, selection, links, focus ring |
| `accent-light` | `#5B9BFF` | `#5B9BFF` | Hover on accent things |
| `accent-dark` | `#134FB0` | `#134FB0` | Pressed accent things |
| `accent-text` | `#1F6FEB` | `#5B9BFF` | Accent-coloured text (links) |
| `surface-base` | `#F7F9FC` | `#0F1622` | Window / page background |
| `surface-card` | `#FFFFFF` | `#172131` | Cards, menus, dialogs |
| `border-soft` | `#E3E8F0` | `#26324A` | 1 px card and control outlines, dividers |
| `text-primary` | `#0B1220` | `#E8EEF8` | Titles, values, body |
| `text-secondary` | `#4A5568` | `#A9B6CC` | Captions, subtitles, placeholders |
| `paused` | `#8A94A6` | `#8A94A6` | Off / paused / disabled indicators |

Derived states (use these rather than inventing new colours):
- **Selected nav item / selected row:** `accent` at 12% opacity behind it, plus a 3 × 16 px `accent` bar on its left edge.
- **Hover on a card or nav item:** `text-primary` at 4% opacity over the surface.
- **Disabled:** the whole card at 40% opacity; it stays visible.
- **Focus (keyboard):** 2 px `accent` outline, 2 px offset, on the focused control.

Contrast (WCAG): body and caption text reach 7:1 or more on both surfaces in both modes; white on `accent` (primary buttons) 4.6:1; `accent-text` 4.6:1 light, 5.8:1 dark. `accent` itself is only 3.5:1 on dark cards: enough for toggles and outlines (3:1), not for text, which is why links use `accent-text`. Re-check all of these if you change the accent.

## 3. Typography

Font: **Segoe UI Variable** on Windows (Display cut for 20 px and up, Text cut below), falling back to `Segoe UI`, then the platform UI font (`system-ui, -apple-system, "Inter", sans-serif`).

| Style | Size | Weight | Colour |
|---|---|---|---|
| Page title | 28 | 600 | text-primary |
| Section title | 20 | 600 | text-primary |
| Subtitle (large) | 16 | 600 | text-primary |
| Row title | 14 | 600 | text-primary |
| Body | 14 | 400 | text-primary |
| Caption | 12 | 400 | text-secondary |

Sentence case everywhere. No all-caps, no italics for emphasis.

## 4. Space, shape, size

- **Spacing scale:** 4, 8, 12, 16, 24, 32. Nothing else.
- **Corners:** 8 px on cards and dialogs, 4 px on controls (inputs, buttons, selects), fully round on toggles.
- **Borders:** 1 px `border-soft`. No shadows on cards (a soft shadow only on menus and dialogs that float).
- **Window:** default 920 × 640, minimum 760 × 520. On Windows 11, a translucent Mica/acrylic backdrop if the platform offers it; otherwise `surface-base`.
- **Icons:** one outline icon set (Fluent System Icons, or the nearest: Lucide, Material Symbols Outlined), 24 px in navigation, 20 px in cards.

## 5. Layout

```
+--------------------------------------------------------------+
| [icon] App name                                    title bar |  32 px, part of the window
+-----------------+--------------------------------------------+
| (o) Home        |  Page title                    (28 / 600)  |
| [=] Clean-up    |  One-line subtitle            (14, second.)|  24 px gap below
| (o) Prediction  |  +--------------------------------------+  |
| (o) Shortcuts   |  | [i]  Row title              [ toggle ]|  |  card, 8 px apart
|                 |  |      One-line caption                 |  |
|                 |  +--------------------------------------+  |
|                 |  +--------------------------------------+  |
|                 |  | [i]  Row title              [select v]|  |
| (o) About       |  +--------------------------------------+  |
+-----------------+--------------------------------------------+
  rail 220 px        page padding: 16 top, 32 sides, 32 bottom
```

- **Rail:** 220 px wide, one item per page (icon + name, 40 px tall), the about/help page pinned at the foot. No back button, no hamburger on desktop widths; below about 640 px the rail may collapse to icons.
- **Page:** title, subtitle (what the page is for and "Changes save as you make them."), then the cards. The page scrolls as a whole; nothing inside a page scrolls on its own.
- **Content width:** cards stretch with the window; keep text lines under about 80 characters.

## 6. Components

**Setting card** (the core pattern)
- Container: `surface-card`, 1 px `border-soft`, 8 px corners, 16 px padding, min height 56 px, 8 px below it.
- Left: 20 px icon, 16 px gap, then a stack of row title + caption (2 px between).
- Right: the control, vertically centred, 16 px from the edge.
- Whole-card hover state (see derived states); clicking the card's empty area focuses its control.

**Controls inside cards**
| Need | Control | Size |
|---|---|---|
| On / off | Toggle switch | 40 × 20, 12 px knob; on = `accent` track, off = `border-soft` outline with `paused` knob |
| One of many (4+) | Select / dropdown | min width 140, max 300, height 32, 4 px corners |
| A number in a range | Slider + its value beside it | slider 160 wide; value 14 / 600, right-aligned in 80 px ("0.7 s") |
| Two or three choices that need explaining | Radio group inside the card | each option = 14 / 600 name + caption, indented to line up with the title |
| Related extra settings | Expander card | same header; chevron on the right; children inset 16 px |
| An action | Button | height 32, 4 px corners; primary = `accent` fill, white text; secondary = card fill + border |

**Nav item:** 40 px tall, 8 px inset from the rail edges, 4 px corners; icon 24 px, 12 px gap, name 14 / 400 (600 when selected).

**Empty and error states:** one sentence in `text-secondary` inside the card, saying what to do next. Errors in a card caption, never a popup for a setting.

## 7. Writing

- **Titles say what happens**, as a person would put it: "Wait after you stop typing", "Fix the whole paragraph". Not "Pause threshold", not "Enable paragraph mode".
- **Captions are one sentence**, about 20 words at most, ending with a full stop: "How long to pause before your text is checked."
- **Use real numbers in plain units:** "Frees about 4 GB of memory. It reloads in about 3 seconds."
- **Choices:** a name and one sentence each; the recommended one ends with "Recommended."
- **Reassure briefly where it matters:** "Nothing you type leaves your PC."
- No jargon, no internal names, no exclamation marks, no "Please", no "Successfully".

## 8. Accessibility

- Every control has an accessible name equal to its card title.
- Full keyboard use: Tab through rail then cards, Space toggles, arrows move in selects, sliders and radio groups.
- Check layouts at 100% and 200% scaling: nothing clips or overlaps.
- Never use colour alone for state: a toggle's knob moves, a selected item is bold as well as tinted.

## 9. Starters

### CSS custom properties (any web app)

```css
:root {
  --accent: #1F6FEB; --accent-light: #5B9BFF; --accent-dark: #134FB0; --accent-text: #1F6FEB;
  --surface-base: #F7F9FC; --surface-card: #FFFFFF; --border-soft: #E3E8F0;
  --text-primary: #0B1220; --text-secondary: #4A5568; --paused: #8A94A6;
  --font: "Segoe UI Variable Text", "Segoe UI", system-ui, -apple-system, "Inter", sans-serif;
  --font-display: "Segoe UI Variable Display", "Segoe UI", system-ui, -apple-system, "Inter", sans-serif;
  --radius-card: 8px; --radius-control: 4px;
}
@media (prefers-color-scheme: dark) {
  :root {
    --surface-base: #0F1622; --surface-card: #172131; --border-soft: #26324A;
    --text-primary: #E8EEF8; --text-secondary: #A9B6CC; --accent-text: #5B9BFF;
  }
}
a { color: var(--accent-text); }
body { margin: 0; background: var(--surface-base); color: var(--text-primary); font: 14px/1.45 var(--font); }
.page { padding: 16px 32px 32px; }
.page-title { font: 600 28px/1.2 var(--font-display); margin: 0 0 4px; }
.page-subtitle { color: var(--text-secondary); margin: 0 0 24px; }
.card { display: flex; align-items: center; gap: 16px; min-height: 56px; padding: 12px 16px; margin-bottom: 8px;
        background: var(--surface-card); border: 1px solid var(--border-soft); border-radius: var(--radius-card); }
.card:hover { background: color-mix(in srgb, var(--surface-card), var(--text-primary) 4%); }
.card .text { flex: 1; }
.card .title { font-weight: 600; }
.card .caption { font-size: 12px; color: var(--text-secondary); margin-top: 2px; }
.toggle { appearance: none; width: 40px; height: 20px; border-radius: 10px; border: 1px solid var(--paused);
          position: relative; cursor: pointer; flex: none; }
.toggle::after { content: ""; position: absolute; top: 3px; left: 3px; width: 12px; height: 12px; border-radius: 50%;
                 background: var(--paused); transition: transform .15s; }
.toggle:checked { background: var(--accent); border-color: var(--accent); }
.toggle:checked::after { background: #fff; transform: translateX(20px); }
:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
```

```html
<main class="page">
  <h1 class="page-title">Clean-up</h1>
  <p class="page-subtitle">Choose when and how your typing is tidied up. Changes save as you make them.</p>
  <label class="card">
    <span class="text">
      <div class="title">Fix the whole paragraph</div>
      <div class="caption">Also corrects text you pasted earlier in the paragraph.</div>
    </span>
    <input type="checkbox" class="toggle" checked aria-label="Fix the whole paragraph">
  </label>
</main>
```

### Tailwind (add to `theme.extend`)

```js
colors: {
  accent: { DEFAULT: '#1F6FEB', light: '#5B9BFF', dark: '#134FB0' },
  surface: { base: 'var(--surface-base)', card: 'var(--surface-card)' },
  line: 'var(--border-soft)', ink: 'var(--text-primary)', muted: 'var(--text-secondary)',
},
borderRadius: { card: '8px', control: '4px' },
// keep the CSS variables block above for light/dark; use bg-surface-card, border-line, text-muted, etc.
```

### WPF (WPF-UI library)

`FluentWindow` with `WindowBackdropType="Mica"` and a `TitleBar`; a left `NavigationView` (`OpenPaneLength="220"`); each setting a `CardControl` with `Icon`, a header of two `TextBlock`s (row title, caption) and a `ToggleSwitch` / `ComboBox` as content. Put the tokens in a `ResourceDictionary` as `Color` + `SolidColorBrush`, reference them only with `DynamicResource`, and swap the light/dark values when Windows changes theme. Apply your accent with `ApplicationAccentColorManager.Apply` so the system accent doesn't override it.

### WinUI 3 / Windows App SDK

`MicaBackdrop`, `NavigationView` with `PaneDisplayMode="Left"`, and `SettingsCard` / `SettingsExpander` from the Windows Community Toolkit for the rows. Override `AccentFillColorDefaultBrush` and friends with the accent above.

### Other stacks

React: Fluent UI (`@fluentui/react-components`) with a custom brand ramp built from `#1F6FEB`. Flutter / SwiftUI / Qt: build the card from the spec in section 6 and keep the tokens in one theme object.
