# Security policy

## Report a vulnerability

Report a security problem privately, not in a public issue:

1. Open the [Security tab](https://github.com/ajdailey/qkeyhold/security) of the
   repository.
2. Select **Report a vulnerability**.
3. Describe the problem, the QKeyhold version or commit, your system and the
   steps that show it.

Leave real databases, passwords and key files out of the report. Make a new
database with invented entries if one is needed to show the problem.

Only the maintainer and the people added to the report can read it. The report
is published as an advisory after a fix is available.

## Supported versions

QKeyhold has no release yet. Fixes go to the `main` branch.

## Known limits

The code that reads databases clears passwords, keys and the fields of entries from
memory after use. Some data can still be read there:

- **Copies of the .NET runtime.** The runtime and its libraries copy some of this
  data while a database opens. QKeyhold cannot clear these copies. They stay until
  the memory is used again.
- **Texts outside the entry fields.** Names of groups, fields and attachments,
  group notes and tags are not cleared.
- **Other programs of your account.** On most systems, a program that runs under
  your account can read the memory of your other programs. A build of QKeyhold
  that runs on the .NET runtime also accepts requests of such a program to write
  all its memory to a file.

Do not open a database on a computer you do not trust.

## Audits

No person outside the project has audited the security of QKeyhold.
