# qkeyhold-dist

`src/icons/` holds the application icon: `qkeyhold.svg` and `qkeyhold-light.svg`
are the sources, and `tools/icons.sh` renders `qkeyhold.ico` and
`QKeyhold.icns` from them. The dark icon is the application icon; the light one
is for light backgrounds.

`src/notices/` holds the license texts that `scripts/notices.py` cannot take from a
package: those of Avalonia, MicroCom and Tmds.DBus, from their repositories. See
[License notices](../docs/building.md#license-notices).
