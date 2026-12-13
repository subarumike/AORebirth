# Adonis Abyss water exit policy

Reported: traversal northwest/north/northeast from the Clan Lament Lagoon
statue and north of the Dalja sanctuary landing returns players to their save.

Proven: the original Adonis Abyss water data contains eleven meshes with flags
0x152. The existing zoning-water baker matches any 0x10 bit and defaults an
unlisted playfield to the character's save point. Thus ordinary underwater
liquid becomes a save-point exit. The Clan statue's original destination
(2232,56,1522) and the configured Dalja sanctuary water landing
(1961,1.2,2460) both fall inside these volumes.

The existing WaterExits policy now explicitly selects no zoning-water flags
for playfield 4873. This changes neither collision nor movement validation,
underwater height simulation, environmental equipment checks, native door
routes, nor the legitimate surface/garden fall exits. Adonis City remains
4872; Adonis Abyss is 4873.

The focused regression loads the actual canonical Water.dat bytes, reproduces
all eleven save-point triggers, checks the reported landing neighborhoods,
and verifies absence of those triggers in both travel directions after the
policy change. Surface Adonis and Dalja sanctuary zoning-water triggers remain.
This is a server trigger verification, not original-client traversal acceptance.
