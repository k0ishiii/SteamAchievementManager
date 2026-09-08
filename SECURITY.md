# Security Policy

## Supported Versions

Security fixes are made against the current `8.0.x` line only. Earlier releases are no
longer maintained and will not receive backported fixes; please upgrade before reporting
an issue against them.

| Version | Supported          |
| ------- | ------------------ |
| 8.0.x   | :white_check_mark: |
| 7.x     | :x:                |
| < 7.0   | :x:                |

## Reporting a Vulnerability

Please **do not** open a public issue for a suspected security vulnerability. Report it
privately through GitHub's Security Advisories instead:

1. Go to the [Security tab](../../security) of this repository.
2. Select **Report a vulnerability** to open a new private advisory.
3. Describe the issue: affected version, a reproduction case if you have one, and its
   impact (e.g. what a successful exploit would let an attacker do).

You can also start a draft advisory directly at
[github.com/k0ishiii/SteamAchievementManager/security/advisories/new](https://github.com/k0ishiii/SteamAchievementManager/security/advisories/new).

A private advisory is visible only to the maintainers and whoever you invite into it,
which gives everyone room to work out a fix before any detail becomes public. There is no
fixed SLA, but reports are triaged as they arrive; expect an initial response acknowledging
the report, followed by either a request for more detail or a plan for a fix.

## Scope

SAM is a local desktop tool that talks to a Steam client already running on the same
machine, over Steam's own local IPC pipe (`steamclient.dll`). Reports concerning that
local interaction — for example, an untrusted schema, cache file, or IPC payload causing
memory corruption or a crash inside `SAM.API` or `SAM.Core` — are in scope. General
feature requests, and issues with Steam itself or with games' own achievement data, are
not; please file those as a regular issue instead.

## Security posture

This section describes what has been reviewed, not a guarantee.

The 8.0.0 release followed a structured review of the areas where untrusted input reaches
sensitive operations. Data that originates outside the application — Steam's cached stat
schemas, `loginusers.vdf`, downloaded artwork and the game list, on-disk cache entries and
imported snapshot files — is treated as untrusted at every point where it reaches a
filesystem path, a parser, a native call or a URL:

- Values read from Steam's own config files are validated against the shape they are
  expected to have before being composed into a path, and are rejected rather than
  rewritten when they do not match.
- Every file read that is influenced by external data is bounded by an explicit size limit
  checked before the read, not after it.
- Cache entries are content-addressed, so no external string reaches a cache path.
- Parsers are bounded against unbounded nesting and memory growth, and reject malformed
  input rather than partially accepting it.
- The shipped applications carry no third-party runtime dependencies.

No verified vulnerability is currently known in the supported release. That is a statement
about what has been found, not a claim that none exists — if you find one, the reporting
process above is the fastest way to get it fixed.
