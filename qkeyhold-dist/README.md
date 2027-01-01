# qkeyhold-dist

`src/icons/` holds the application icon: `qkeyhold.svg` and `qkeyhold-light.svg`
are the sources, and `tools/icons.sh` renders `qkeyhold.ico` and
`QKeyhold.icns` from them. The dark icon is the application icon; the light one
is for light backgrounds.

`src/icons/standard/` holds the 69 icons of entries and groups, which `qkeyhold-ui-avalonia`
has as resources: `tabler/` from Tabler Icons 3.65.0, unchanged, and `own/`, drawn for
QKeyhold on the same grid.

`src/notices/` holds the license texts that `scripts/notices.py` cannot take from a
package: those of Avalonia, MicroCom, Tmds.DBus and Tabler Icons, from their repositories. See
[License notices](../docs/building.md#license-notices).
