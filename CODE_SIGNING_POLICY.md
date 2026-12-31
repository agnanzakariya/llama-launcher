# Code signing policy

**Status:** releases up to 1.0.3 are not signed by SignPath Foundation. Version 1.0.3 is signed with the author's own self-signed certificate; earlier versions are unsigned. This project is preparing an application to SignPath Foundation.

The following applies to releases signed after the application is approved:

> Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

## Team roles

- Committers and reviewers: [Agnan Zakariya](https://github.com/agnanzakariya)
- Approvers: [Agnan Zakariya](https://github.com/agnanzakariya)

Changes proposed by anyone else are reviewed by a committer before they are merged. Every signing request is approved manually.

## Builds

Signed releases are built from this repository by [GitHub Actions](.github/workflows/build.yml) on GitHub-hosted runners. Only files built from this project's source are signed under this policy. The .NET runtime files in the SelfContained installer keep their original state.

## Privacy

See the [privacy policy](PRIVACY.md). The app contacts GitHub to check for updates, and this can be turned off.

## Reporting a problem

Report a suspicious signed file in [GitHub Issues](https://github.com/agnanzakariya/llama-launcher/issues) or to support@signpath.io.
