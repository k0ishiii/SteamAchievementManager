# Security Policy

## Supported Versions

Security fixes are made against the current `9.0.x` line only. Earlier releases are not
maintained and receive no backported fixes; please check that a problem still occurs in the
latest release before reporting it.

| Version | Supported          |
| ------- | ------------------ |
| 9.0.x   | :white_check_mark: |
| 8.3.x   | :x:                |
| < 8.3   | :x:                |

SAM 8.3.x and earlier run on .NET 8, which Microsoft stopped supporting on 10 November 2026: flaws in
the .NET 8 runtime itself are no longer fixed. SAM 9.0.0 runs on .NET 10, supported until
November 2028; update to it.

## Reporting a Vulnerability

The repository is private: only the people who have access to it can read this policy, see its
issues or report anything. GitHub's private vulnerability reporting and repository security
advisories are not available to a private repository on the free plan.

Report a suspected vulnerability in an issue with the **security** label. Say which version is
affected, how to reproduce the problem and what it would let an attacker do, and leave out
anything secret: no passwords, tokens or Steam login files. Everyone with access to the
repository can see its issues, and they would become public if the repository ever did.

Before the repository is made public, private vulnerability reporting is to be turned on and
this section rewritten to make it the only channel.

There is no fixed response time. A report is acknowledged, then answered with a request for
more detail or a plan for a fix.

## Scope

SAM is a local desktop tool that talks to a Steam client already running on the same
machine, over Steam's own local IPC pipe (`steamclient.dll`). Reports concerning that
local interaction — for example, an untrusted schema, cache file, or IPC payload causing
memory corruption or a crash inside `SAM.API` or `SAM.Core` — are in scope. General
feature requests, and issues with Steam itself or with games' own achievement data, are
not; please file those as a regular issue instead.

## Security posture

This describes what has been reviewed, not a guarantee.

- Data from outside the application is treated as untrusted wherever it reaches a file path,
  a parser, a native call or a URL: Steam's cached schemas, the Steam
  install path in the registry, downloaded artwork and the game list, cache entries and
  imported snapshots. It is checked against the shape it should have, and rejected rather than
  repaired when it does not match.
- Every read and every download that external data can influence has a size limit, checked
  before or while the data arrives, never after. Parsers are bounded against deep nesting and
  runaway growth.
- Cache entries are content-addressed, so no external string becomes part of a cache path.
- The two shells start each other by full path, and never search the working directory or
  `PATH` for one another.
- Writes go only to the Steam account a window was opened for, and are reported as stored
  only once Steam has confirmed exactly what was sent.
- The account's name and avatar are read from the running Steam client only. They are kept in
  memory, never written to disk or sent anywhere, and the SteamID64 appears only in the badge's
  tooltip.
- The shipped applications carry no third-party runtime dependencies, BinaryFormatter is
  disabled, and release assemblies record no folder of the machine that built them.

Each release's security-relevant changes, and the audits behind them, are recorded in
[CHANGELOG.md](CHANGELOG.md).

No verified vulnerability is currently known in the supported release. That is a statement
about what has been found, not a claim that none exists.
