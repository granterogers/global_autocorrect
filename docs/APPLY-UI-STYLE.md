# Prompt: apply the Fluent settings UI style to this app

Paste this file into a repository (or into the chat) and ask your AI coding assistant to follow it.

---

You are restyling this application's interface to a set design: a calm, Windows 11 Settings-style look with a Mica window, a left navigation rail, one rounded card per setting with a plain-English caption, one blue accent, and light and dark mode that follow Windows.

## The guide

The design is defined in **UI-STYLE.md**. Use it as the source of truth for every colour, size, style and label.
- If the repo has a copy (search for `UI-STYLE.md`), use that.
- Otherwise read it from: https://raw.githubusercontent.com/granterogers/global_autocorrect/main/docs/UI-STYLE.md and save a copy as `docs/UI-STYLE.md` in this repo, so the design stays with the code.

Read the whole guide before changing anything. Its values are exact: don't approximate them or invent new colours.

## How to work

1. **Look first.** Find the UI framework (WPF, WinUI, WinForms, web, other), the windows, pages and dialogs, how they're styled now, and how the app is built and tested. Summarise what you found and your plan in a few lines before editing.
2. **WPF:** follow section 7 of the guide. Add the WPF-UI package and the `Theme` files (`Tokens.xaml`, `Components.xaml`, `Palette.cs`, `ThemeService.cs`) with this app's namespace in place of `YourApp`, merge them in `App.xaml`, and start the theme service at startup.
   **Not WPF:** keep the framework. Carry over the guide's tokens (colours for light and dark, type scale, spacing, corners), layout (left rail, page title and subtitle, one card per setting) and writing rules into that framework's own theming. Use its closest controls. Don't rewrite the app in WPF unless asked.
3. **Restyle, don't re-engineer.** Change how things look and are worded, not what they do. Keep every setting, command, binding, event handler and saved value working as before. If a change would need new behaviour (for example, removing a Save button because settings would apply at once), list it and ask first.
4. **Move one window or page at a time:** main window shell (Mica, title bar, navigation rail), then each settings page as title, subtitle and setting cards, then dialogs and smaller windows.
5. **Words:** rewrite titles and captions to the guide's writing rules (sentence case, a title that says what happens, a one-sentence caption). Keep the meaning; never invent features or numbers. Mark any caption you weren't sure about so a person can check it.
6. **Accessibility:** every control's accessible name equals its title, cards aren't extra Tab stops, and no colour on its own shows a state.

## Done means

- The app builds with no new errors or warnings, and the existing tests still pass.
- You ran the app and looked at every window you changed in both light and dark mode: no black icons or text on dark backgrounds, nothing clipped at 100% and 200% display scaling. Say how you checked, and what you couldn't check.
- No hex colour appears outside the token files.
- A short report: what changed, what was left as it was and why, anything that needs a person's decision.

Ask before deleting files, adding dependencies other than the one the guide names (WPF-UI), or changing behaviour.
