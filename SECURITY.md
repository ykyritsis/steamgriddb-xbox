# Security

## Report a problem

Please [report it privately](https://github.com/ykyritsis/steamgriddb-xbox/security/advisories/new), not in a public issue. Only the newest release gets fixes.

## Check a download

Every release is built by [GitHub Actions](.github/workflows/build.yml) from the source in this repository. From 2.6.20 on, each one comes with proof of that.

- **Built here:** with the [GitHub CLI](https://cli.github.com/), run `gh attestation verify <file> -R ykyritsis/steamgriddb-xbox`.
- **Not changed on the way:** compare `Get-FileHash <file>` with `SHA256SUMS.txt` in the release.
- **Signed by this project:** the installer only accepts packages signed with the certificate `BFF084C2DE8DB1D0954F498926B9A8F95F39B3A8`. Windows checks the signature again, and the widget's own updates too.

The certificate is the project's own, so Windows does not know it and asks you to trust it once. It can only be used to check packages signed with the same key. `Uninstall.cmd` can remove it.

## What the widget can do

Game Bar widgets run in a sandbox. `LibraryManagerHelper.exe` does what the sandbox can't, with your own rights and not as administrator. Windows asks for permission in the few cases that need more. The source is in [Helper](Helper), and what "Undo everything" takes back is in [Undo.cs](Helper/Library/Undo.cs).
