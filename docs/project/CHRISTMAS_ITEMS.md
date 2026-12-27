# Outdoor Christmas item behavior

## Historical and reversible items

| Source | Runtime behavior | Evidence and limits |
| --- | --- | --- |
| [285004](https://auno.org/ao/db.php?id=285004) | PFMN → XMSPFM → 156763 Perfumed Morning Robe, QL1 | The historical PFMN dump names the 2001 robe. Its current name loses the suffix. Reusing the existing leaf preserves the assigned hash. No stock, spawn or free dispenser was added. |
| [274213](https://auno.org/ao/db.php?id=274213) | D7EQ | **INFERRED** from [the earlier edition](https://auno.org/ao/db.php?id=274213&patch=17070200) of this exact source. The current D7EQ dump failed. Keep the original eleven carryable outcomes separate. Only M9GQ has a recorded CheerL33T figure opening. Their exact retail membership and weights for this edition are unverified. |
| 294035 / 294036 | Sad and Happy Snowman Masks exchange in both directions | Native use and destruction programs, complementary descriptions, QL1 meshes and names support HPSW → 294036 and QLTX → 294035. |
| 289572 | Atrox receives 289570 and 289571, other breeds receive 289565 and 289566 | Native breed predicates and hand-specific items. The order of the two grants per breed is inferred. Require space for both and preserve the source if either cannot be delivered. |
| 289240 | Vacuum Packed Santa Outfit grants both SAHT and XBXE | Keep the existing low and high IDs of both QL1 families. Requiring room for both before retiring the container is a reconstructed safety check. The old hat mentions a played-time limit which remains unverified. |
| 303442 | 303467, 303473, 303468, 303469, 303470 | Five native grants and five-slot gate. The bundle lists the two transformations, two Halloween pets and Winter Leet Pet. Individual hash order follows the description. |

The historical gifts, masks and bundles use existing checked inventory exchanges. Source-specific use bindings in ItemBehavior.json isolate bundle transactions from unrelated multi-action items. No grant was added to the current hunt or holiday printer. PFMN is also listed under 0AAL, FL5C, JVE8 and QQHH. No current item program or external GameData reference uses those parents.

## Item actions

- 259894, 274313, 274320 and replicas 289274–289276 summon DNSN, DRMC or DNMR. The definitions give level 100 and 30 seconds. Applying the native lifetime and treating them as noncombat toys are reconstructed safeguards. The server has no captured dance animation sequence.
- 259922 Fruit Cake, 289461 A Ski, 289501 Giant Snow Shovel and 289527 Crunk Goblet have a wearer HeadText as their sole native action. Reuse the normal Use announcement and native charge flags. Holiday holograms 259897 and 289588 have lock and graphics effects. An announcement does not verify how the official client renders text or visual effects.
- 301770 uses WGAK to place non-carry 301781 for 300 seconds. The tool remains with the owner.
- Snowflake etchers 284980, 284981, 284982, 284983, 284999, 285000, 284985 and 284986 grant one QL1 spray via CANY, CSNR, CMNS, CINY, HLNN, HLNO, HLNS and HINS respectively. These yield 284636, 284720, 284721, 284722, 284739, 284742, 284776 and 284780. The reusable tools lock Mechanical Engineering for 50 seconds. The local capacity check protects existing overflow before the skill lock. It also runs at use completion.
- Crystals 301751 and 303467 teach transformations 301772 (Antleet, 284637) and 288774 (L33t, 17655). The native buff controls the model and cancellation. The other transformation from 303442, crystal 303473, teaches 290584. Its predicate 127 referencing 290429 has no established server interpretation. Keep that cast fail-closed pending measurements with and without an existing form.
- Holograms 289268, 259939, 289271, 284715, 284716 and 289272 also use the native visual and lock path. Snowballs 259898, 284713, 289273 and 294023 point to nanos 259902, 284859, 284859 and 294174 respectively. The last includes a robot speech function with no supported playback. These links alone do not establish snowball gallery encounter behavior.
- 300851 uploads 300850, which summons HFLC. 303470 uploads 285056, which summons 4P1D. Both use pet slot 4001 with 1,800-second duration. Keep the existing slot checks, movement, dismissal and upload rules.

**UNVERIFIED** Exact D7EQ membership, branch order, visual playback, toy choreography and behavior across an official-client relog need retail observation. Tests use local inventory and server behavior. Bindings do not establish a new source of these historical items.
