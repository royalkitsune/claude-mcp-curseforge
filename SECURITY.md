# Security policy

## Supported versions

Only the latest version is supported. Fixes ship as a new version of the plugin and its Docker image. This repository has no
tagged GitHub releases.

## What counts as a security issue

This is a local MCP server that Claude launches on your computer. Please report privately if it could:

- send your CurseForge API key anywhere other than api.curseforge.com, or write it to disk, logs or tool output
- read or write files outside the profile folders you point it at, apart from its own cache and config folder
- download, run or load mod jars, or run shell commands
- be steered by text inside a mod name, summary or file (prompt injection) into doing any of the above

Also report anything in this repository that looks tampered with, such as a build whose checksum does not match.

Wrong results, a missed dependency or a crash are normal bugs: open a public issue.

## How to report

Use **Security > Report a vulnerability** in this repository (GitHub private vulnerability reporting). Do not open a public issue for a security problem. Never include your API key in a report.

## What to expect

This is a one-person project with no bug bounty. I aim to reply within 7 days, and to ship a fix or a clear decision within 30 days.
