# Adding a language

This example adds German (`de`). Paths are relative to `src/`.

1. Copy `AndroidDeviceExplorer.Core/Localization/Strings.resx` to `Strings.de.resx`, and translate the values. Keep the names and the placeholders such as `{0}`.
2. In `AndroidDeviceExplorer.Vsix`, copy and translate:
   - `Commands.en.vsct` to `Commands.de.vsct`: only the text inside `<Strings>`
   - `VSPackage.en.resx` to `VSPackage.de.resx`
   - `fr/Extension.vsixlangpack` to `de/Extension.vsixlangpack`
3. Add these files to `AndroidDeviceExplorer.Vsix.csproj`, like the French ones.
4. Add `de` to `LanguageConverter` in `GeneralOptionsPage.cs`.
5. Add `de` to `LocalizationTests.Languages`, then run the tests. They check that no text or placeholder is missing.

A missing text appears in English. Languages written from right to left, such as Arabic, change the direction of the window by themselves.
