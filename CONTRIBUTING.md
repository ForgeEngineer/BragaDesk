# Changing BragaDesk

Thank you for wanting to help. Anyone can open a pull request. Luis Bragagnolo reviews each one and decides what goes into `main`.

For anything big, ask in [Discussions](https://github.com/ForgeEngineer/BragaDesk/discussions) first, so nobody works for nothing.

## Before you start

- Read [CLAUDE.md](CLAUDE.md). It has all the rules and decisions, for people and for AI tools.
- Set up the project as the [README](README.md#setup-step-by-step) shows.

## Your pull request

- **One change per pull request, with tests.** Say what it changes and why.
- **Run the tests before you send it**, in the main folder of the project:

  ```powershell
  dotnet test
  .\tools\e2e.ps1
  ```

- **Invented data only**, also in tests and screenshots. Never real customer data, passwords or keys.
- **Only send work that is yours to share.** It becomes part of BragaDesk under the same [license](LICENSE.md).

## What happens next

A reply may take a few days. Luis may say no, even to good work, when it doesn't fit the project.

## Not a change?

Bugs, questions and security problems: see [Bugs, ideas and changes](README.md#bugs-ideas-and-changes). Never report a security problem in public.
