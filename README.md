[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.InternetSource.Ftp?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.InternetSource.Ftp?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Ftp/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.InternetSource.Ftp/plugin-tests.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Ftp/actions/workflows/plugin-tests.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.InternetSource.Ftp/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Ftp/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# FTP Internet Source

FTP is a classic protocol for exchanging files between computers over the internet, and many
sites still publish large file archives through it. This plugin adds it to SkyCD as an internet
source: you pick a server, and SkyCD catalogs the files there like folders on your own computer,
with names, sizes, and modification dates, without copying anything first. Plain FTP, encrypted
FTPS, and SSH-based SFTP are all supported.

## Installation

### From the SkyCD marketplace (recommended)

1. Open SkyCD and go to **Options → Plugins**.
2. Search for "FTP Internet Source" in the marketplace and choose **Install**.
3. SkyCD activates the plugin; restart is not required.

### Manual installation

1. Download the latest `SkyCD.Plugin.InternetSource.Ftp.*.nupkg` from the
   [releases page](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Ftp/releases).
2. A `.nupkg` file is a ZIP archive: extract it and copy the plugin files (the plugin itself is
   `lib/net10.0/SkyCD.Plugin.InternetSource.Ftp.dll`) into a new folder under your SkyCD plugin
   folder (set under **Options → Plugins → Plugin folder**).
3. In **Options → Plugins**, rescan the plugin folder if SkyCD does not pick the plugin up.

## Usage

1. In the SkyCD main window, click **Add** on the toolbar to open the **Add To List** dialog and
   choose **From Internet**.
2. Pick the server type from the **Source** list: **ftp** (port 21), **ftps** (FTP with TLS
   encryption, port 990), or **sftp** (file transfer over an encrypted SSH connection, port 22).
3. Fill in the setup fields:
   - **Host**: the server name or address, for example `files.example.com`.
   - **Port**: pre-filled with the default for the chosen type. For **ftp**, switching the TLS
     mode also switches the port between 21 and 990, as long as you have not changed it yourself.
   - **Remote folder**: the path to catalog, for example `/pub/docs`.
   - **Anonymous** (ftp and ftps): ticked by default; untick it and enter **Username** and
     **Password** when the server requires a login.
   - **TLS mode** (ftp and ftps): Off, Explicit TLS, or Implicit TLS.
   - **Sync automatically**: refreshes the folder when the server changes.
4. **sftp** has no anonymous access: enter a **Username** plus either a **Password** or an SSH
   **private key file** with an optional passphrase. Press **Check** to read the server's host key
   and its SHA256 fingerprint, then press **Trust** to accept it. SkyCD refuses to connect until
   a host key is trusted, and asks again when the key of a previously trusted server changes.
5. Confirm. SkyCD connects to the server and reads the remote folder before it creates anything,
   so problems surface right away: an unreachable host, rejected credentials, an invalid TLS
   certificate, or an untrusted SSH host key are all reported on the setup form.
6. SkyCD then scans the folder recursively and creates a catalog folder whose entries mirror the
   files on the server. Each entry keeps its name, size, last modification date (normalized to
   UTC), and the server-side permission string where the server reports one. Entries also record
   the full path on the server.

You can also drag an `ftp://`, `ftps://`, or `sftp://` address onto the SkyCD window; the same
setup form opens. Individual files in a server folder can be copied out to your computer from
SkyCD. The saved connection settings, including the password, are stored with the catalog folder
as hidden values.

With **Sync automatically** on, SkyCD scans the server again each time the folder is opened and
removes entries that no longer exist there. With it off, the folder keeps the result of its first
scan.

## Behaviour and limits

- Scans start at the chosen folder and walk every subfolder; symlinks to directories on SFTP are
  resolved so a link cycle cannot trap the scan.
- FTPS certificates must validate against the system trust store, and the encrypted data channel
  has no plaintext fallback: a server that refuses encryption fails the connection instead of
  silently downgrading.
- FTP data connections are passive, which works through most firewalls. Exact file sizes and
  timestamps are kept even when the plain directory listing only carries minute-level dates.
- Connections time out after 15 seconds, and a read or write that stalls for 20 seconds is treated
  as a disconnect.
- The plugin only catalogs and downloads: it cannot upload files or change anything on the server.

## Contributing

- Report bugs and request features through [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.InternetSource.Ftp/issues).
- To fix a bug or add a feature, fork the repository and open a pull request against `main`.
- Development setup: the current .NET SDK (the version is pinned in `global.json`); check out
  [SkyCD](https://github.com/SkyCD/SkyCD) at `main` under `.host/SkyCD` (or point the MSBuild
  property `SkyCDHostRoot` at that checkout); restore requires access to the SkyCD GitHub
  Packages feed.
- Build and test:
  `dotnet build src/SkyCD.Plugin.InternetSource.Ftp/SkyCD.Plugin.InternetSource.Ftp.csproj -c Release`
  and
  `dotnet test tests/SkyCD.Plugin.InternetSource.Ftp.Tests/SkyCD.Plugin.InternetSource.Ftp.Tests.csproj -c Release`.
- The test suite runs against scripted FTP, FTPS, and SSH/SFTP servers that live in the test
  process on the loopback interface, so no real network access or public server is needed.
- After a version bump merges, tag the commit with the package version prefixed by `v`. GitHub
  Actions builds the package, publishes it to GitHub Packages, and attaches it to the GitHub
  Release. The Pages workflow regenerates the marketplace manifest and the NuGet registration feed
  from published releases:
  [marketplace manifest](https://skycd.github.io/SkyCD.Plugin.InternetSource.Ftp/plugins.json) ·
  [NuGet service index](https://skycd.github.io/SkyCD.Plugin.InternetSource.Ftp/index.json).

This plugin is BSD-2-Clause licensed. The FTP and FTPS transport is built on the FluentFTP
library, and the SFTP transport on SSH.NET.