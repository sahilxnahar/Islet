# Security

## Reporting a problem

If you find a way in which Islet could harm somebody, please do not publish the details
before it is fixed.

1. [Open an issue](https://github.com/sahilxnahar/Islet/issues/new) called **Security report**.
2. Say only that you have found something, and which version of Islet it is in. Leave out how
   it works.
3. You will get a reply there with a private way to send the rest.

Islet is made by one person, so please allow a few days for the first answer. Once it is fixed,
the release notes will say what it was, and will thank you by name if you would like that.

## Which versions get fixes

Only the [latest version](https://github.com/sahilxnahar/Islet/releases/latest). In Islet, go to
**Settings → General → Check for updates now** to get it.

## Good to know

- **Islet is not code-signed yet**, so Windows says that it does not know the publisher.
  Download it only from [this project's releases](https://github.com/sahilxnahar/Islet/releases).
  Each file has a `.sha256` beside it, which shows whether it arrived complete.
- **Islet runs without administrator rights.** One small helper asks for them, only if you
  switch fan readings on. The helper is in Islet's own folder, which belongs to your account, as
  it does for every program that installs without an administrator. So a harmful program that is
  already running under your account could swap the helper before you allow it. If you suspect
  one, leave fan readings off.
- [What Islet does with your network and your data](docs/PRIVACY-AND-NETWORK.md) has the details.
