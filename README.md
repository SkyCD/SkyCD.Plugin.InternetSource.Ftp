# SkyCD.Plugin.InternetSource.Ftp

Adds **FTP**, **FTPS** and **SFTP** internet sources to SkyCD 3.0. The plugin contributes the
connection fields for TLS mode and, for SFTP, the explicit SSH host-key panel.

Install **FTP Internet Source** from **Options → Plugins → Browse** and restart SkyCD.

To build, install the .NET 10 SDK and configure the SkyCD GitHub Packages source with a
credential that has `read:packages` access.

The project and its assets live under `src/SkyCD.Plugin.InternetSource.Ftp/`.

```sh
dotnet restore src/SkyCD.Plugin.InternetSource.Ftp/SkyCD.Plugin.InternetSource.Ftp.csproj --locked-mode
dotnet pack src/SkyCD.Plugin.InternetSource.Ftp/SkyCD.Plugin.InternetSource.Ftp.csproj -c Release --no-restore
```

## Standalone tests

~~~sh
dotnet test tests/SkyCD.Plugin.InternetSource.Ftp.Tests/SkyCD.Plugin.InternetSource.Ftp.Tests.csproj -c Release
~~~

## Host integration tests

The **SkyCD host integration** workflow runs on pull requests and can also be started from the
Actions tab. It builds this checkout and runs the corresponding SkyCD host tests.

To run locally, check out SkyCD beside this repository. From this repository:

```sh
pwsh -File ../SkyCD/tools/scripts/ci/test-standalone-plugin.ps1 -PluginProject src/SkyCD.Plugin.InternetSource.Ftp/SkyCD.Plugin.InternetSource.Ftp.csproj
```

## Releases

After a version bump merges, tag the commit with the package version prefixed by `v`. GitHub
Actions builds the package, publishes it to GitHub Packages, and attaches it to the GitHub
Release. The Pages workflow regenerates the marketplace manifest and the NuGet registration feed
from published releases.

[Marketplace manifest](https://skycd.github.io/SkyCD.Plugin.InternetSource.Ftp/plugins.json) · [NuGet service index](https://skycd.github.io/SkyCD.Plugin.InternetSource.Ftp/index.json)
