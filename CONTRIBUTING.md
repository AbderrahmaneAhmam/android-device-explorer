# Contributing

Thank you for helping. You don't need to write code: clear bug reports and translations are just as useful.

## Report a bug or suggest an idea

Search the [issues](../../issues) first, then open a new one with the form. Remove private data, such as pairing codes,
serial numbers and IP addresses. Report security problems privately: see [SECURITY.md](SECURITY.md).

## Change the code

1. For anything larger than a small fix, open an issue first so we can agree on the approach.
2. Fork the repository and create a branch from `main`, such as `fix/pairing-timeout`.
3. Follow the [development guide](docs/development.md) to build and test.
4. Open a pull request against `main`. The build, the tests on .NET 10 and .NET Framework 4.8, and the security scan must pass.

### What we look for

- **One subject per pull request.** Keep unrelated cleanups separate.
- **Android logic belongs in Core**, without any reference to Visual Studio, so it can be tested.
- **New behavior in Core has a test.** A bug fix has a test that fails without it.
- **No text in code.** Add it to every language file: see [Adding a language](docs/adding-a-language.md).
- **Device values are never placed in a shell script.** Pass them through `ShellCommand`, which quotes them.
- **Never log or save** pairing codes or the contents of device files.
- **Never run `adb kill-server`.** It would break the user's debugging session.
- Warnings are errors, and `.editorconfig` sets the style.

Add a line under "Unreleased" in [CHANGELOG.md](CHANGELOG.md) when users will notice the change.

## License

By contributing, you agree that your contribution is licensed under the [MIT license](LICENSE.txt).
Everyone taking part follows the [code of conduct](CODE_OF_CONDUCT.md).
