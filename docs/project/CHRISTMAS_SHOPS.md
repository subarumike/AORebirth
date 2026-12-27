# Outdoor Christmas shopping

## Retail sources and current bindings

**OBSERVED** The [AO Universe Christmas tradeskill workbook](https://www.ao-universe.com/forum/viewtopic.php?p=33286) names five supplies available all year on the Gingerbread Cookies sheet, rows 47–53. The [Eddie guide](https://www.ao-universe.com/guides/classic-ao/location-guides-5/eddie-vendor) places him in Last Ditch. The [Stolt Jensenberg guide](https://www.ao-universe.com/guides/classic-ao/location-guides-5/stolt-jensenberg) identifies the second merchant.

**PROVEN from GameData** The outdoor NPC templates equip these native shops. The original placements have no seasonal gating. Each listed supply is QL1, Unique and NoDrop, with base value 2,000. Prices below are credits at zero Computer Literacy. The existing merchant price calculation applies the skill discount.

| NPC | Playfield and XYZ | Native shop and stock group | Goods | Credits each |
| --- | --- | --- | --- | --- |
| Eddie (N046) | 790, 1216.7761 / 5 / 2825.9065 | 155530 (EDSH), buy 4, sell 100 | Man 274122, Woman 274123 and Heart 274124 cookie cutters | 2,000 |
| Stolt Jensenberg (STJE) | 565, 2173.0215 / 21.299366 / 1544.2668 | 156004 (STJN), buy 4, sell 135 | Cookie Frosting 274126, Personal Food Cooker 274130 | 2,700 |

**INFERRED** The complete EDSH and STJN stock trees are unavailable. The five existing supplemental lines represent documented availability. Native items retain precedence, and a configured database snapshot retains its existing ownership. The supply merchants remain available outside Christmas.

**Local safeguard** The two supplements opt into `ProtectOverflow` in `VendingMachines.json`. If any selected line is protected, the complete purchase must fit main inventory and the retained overflow window before payment. Pending picks count toward capacity. The existing purchase planner checks again under the persistence gate. Other stock, sells, trades and existing overflow contents retain their normal handling. This is a preservation rule. Retail overflow behavior for these supplies is unverified.

## Evidence gaps

**OBSERVED** The checked-in database seed has 676 vendor, 474 vendor-template and 20,546 inventory insert statements. The matching historical SQL, stock staging inputs, retained shop and vendor reports, original equipment dumps and decoded native shop lines yielded no replacement seasonal vendor assignment. This review did not query a running database.

**UNVERIFIED** Christmas Items Shop 259938 (CHIT under CH25) defines QL1 Dancing Mr. Claus 274313 and Dancing Mrs. Claus 274320. The native stock entries alone do not identify an accessible seller. No 259938 placement or owner was found in the outdoor NPC equipment or the 630 canonical Dynels files. The four Phasefront displays remain displays. Bind the shop only after a location-linked VendorFull and ShopUpdate, or an equivalent authoritative placement and stock record, establishes the intended owner, currency and availability.

No retail merchant for Gingerbread Dough 274121 or Christmas Tree Ornaments 245649 was established. The workbook explicitly identifies the dough vendor as unknown. No prices or purchases are added for these two items.
