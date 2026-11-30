"""Wire-only projections for the offline mission trap evidence analyzer."""

import math
import struct

# Shared N3 contracts, with the recovered FullUpdate tails from the original readers.
_CHEST = 0x465A5D73
_MINE = 0x215B5678
_TRAP = 0x59313928
_ACTION = 0x2049527C
_GENERIC = 0x52526858
_DAMAGE = 0x3710256C
_CAST = 0x25314D6D
_CHARACTER = 0x5E477770
_DISARMED = 0x2A253F5F
_INVENTORY = 0x4E536976
_KEYS = {_CHEST, _MINE, _TRAP, _ACTION, _GENERIC, _DAMAGE, _CAST, _CHARACTER, _DISARMED, _INVENTORY}
_ACTION_FILTERS = {
    _ACTION: (33, {0x65, 0x66, 0x73, 108, 109, 112, 140}),
    _GENERIC: (37, {3, 5}),
    _CHARACTER: (29, {98, 107, 190}),
}


class _Reader:
    def __init__(self, data: bytes, offset: int):
        self.data = data
        self.offset = offset

    @property
    def remaining(self) -> int:
        return len(self.data) - self.offset

    def skip(self, size: int) -> None:
        if size < 0 or size > self.remaining:
            raise ValueError(f"Invalid field extent at byte {self.offset}")
        self.offset += size

    def read(self, fmt: str) -> tuple:
        start = self.offset
        self.skip(struct.calcsize(fmt))
        return struct.unpack_from(fmt, self.data, start)

    def expect(self, value: int, field: str) -> None:
        actual, = self.read(">i")
        if actual != value:
            raise ValueError(f"Unexpected {field}: {actual}")

    def scaled_count(self, stride: int) -> int:
        encoded, = self.read(">i")
        if encoded < 1009 or encoded % 1009:
            raise ValueError("Invalid scaled count")
        count = encoded // 1009 - 1
        if count * stride > self.remaining:
            raise ValueError("Scaled array exceeds frame")
        return count


def _full_update(reader: _Reader, key: int) -> dict:
    reader.expect(11, "FullUpdate marker")
    parent = reader.read(">ii")
    position = None
    if parent[0] == 0:
        transform = reader.read(">7f")
        if not all(map(math.isfinite, transform)):
            raise ValueError("Nonfinite FullUpdate transform")
        position = transform[:3]
    playfield, = reader.read(">i")
    reader.skip(10)  # Neutral identity and two stat header bytes.
    stats = {}
    for _ in range(reader.scaled_count(8)):
        stat, value = reader.read(">iI")
        if stat in stats and stats[stat] != value:
            raise ValueError("Conflicting duplicate FullUpdate stat")
        stats[stat] = value
    blob_size, = reader.read(">i")
    reader.skip(blob_size)
    reader.expect(2, "FullUpdate tail marker")

    if key == _CHEST:
        raw_lockable, = reader.read(">i")
        auth_count = reader.scaled_count(8)
        authorization = [reader.read(">ii") for _ in range(auth_count)]
        reader.expect(3, "chest marker")
        return dict(kind="chest", playfield=playfield, parent=parent, position=position,
                    stats=stats, flags=stats.get(0), lockable_raw=raw_lockable, authorization=authorization)

    # Gamecode+A28CA. Preserve encoded flags without inferring server trigger policy.
    reader.skip(20)  # Raw74 and two neutral identities.
    flags, = reader.read(">B")
    if key == _MINE:
        reader.expect(1, "Mine extension marker")
        reader.skip(4)
    return dict(kind="mine" if key == _MINE else "trap", playfield=playfield, parent=parent,
                position=position, stats=stats, flags=flags)


def _inventory(reader: _Reader) -> dict:
    slots, flags = reader.read(">ii")
    tool_slots = []
    occupied_slots = []
    for _ in range(reader.scaled_count(32)):
        slot, _, _, item_type, instance, low, high, quality, _ = reader.read(">iHH6i")
        occupied_slots.append(slot)
        if low == 95576 or high == 95576:
            tool_slots.append(dict(slot=slot, identity=(item_type, instance), low_id=low, high_id=high, quality=quality))
    owner = reader.read(">ii")
    handle, open_flags = reader.read(">ii")
    # InventoryUpdate can be partial. Absence from occupied_slots is not evidence of removal.
    return dict(kind="inventory", owner=owner, tool_slots=tool_slots, occupied_slots=occupied_slots,
                number_of_slots=slots, inventory_flags=flags, handle=handle, open_flags=open_flags)


def decode(packet: bytes, outgoing: bool) -> dict | None:
    """Decode a complete recorded N3 frame. Unrelated frames return None."""
    if len(packet) < 20 or packet[2:4] != b"\x00\x0a":
        return None
    key, = struct.unpack_from(">I", packet, 16)
    if key not in _KEYS:
        return None
    if key in _ACTION_FILTERS:
        offset, relevant = _ACTION_FILTERS[key]
        if len(packet) >= offset + 4 and struct.unpack_from(">i", packet, offset)[0] not in relevant:
            return None

    declared_size, = struct.unpack_from(">H", packet, 6)
    outgoing_zero_size = outgoing and key == _GENERIC and declared_size == 0
    if declared_size != len(packet) and not outgoing_zero_size:
        raise ValueError("N3 frame length disagrees with recorded bytes")
    reader = _Reader(packet, 20)
    identity = reader.read(">ii")
    pass_on, = reader.read(">B")
    if pass_on not in (0, 1):
        raise ValueError("Invalid N3 pass-on marker")

    if key in (_CHEST, _MINE, _TRAP):
        record = _full_update(reader, key)
    elif key == _ACTION:
        action_code, action = reader.read(">ii")
        target = reader.read(">ii")
        record = dict(kind="action", action=action, action_code=action_code, target=target)
    elif key == _GENERIC:
        temporary1, count, action, temporary4 = reader.read(">4i")
        user = reader.read(">ii")
        if reader.remaining % 8:
            raise ValueError("Incomplete GenericCmd target identity")
        targets = [reader.read(">ii") for _ in range(reader.remaining // 8)]
        record = dict(kind="generic", action=action, user=user, targets=targets, temporary1=temporary1,
                      count=count, temporary4=temporary4, outgoing_zero_size=outgoing_zero_size)
    elif key == _DAMAGE:
        hp, delta, damage_type, flags = reader.read(">4i")
        source = reader.read(">ii")
        reader.skip(4)
        record = dict(kind="damage", source=source, delta=delta, damage_type=damage_type,
                      hit_points=hp, damage_flags=flags)
    elif key == _CAST:
        nano, = reader.read(">i")
        target = reader.read(">ii")
        reader.skip(4)
        source = reader.read(">ii")
        record = dict(kind="cast", source=source, target=target, nano=nano)
    elif key == _CHARACTER:
        action, _ = reader.read(">ii")
        target = reader.read(">ii")
        parameter1, parameter2 = reader.read(">ii")
        reader.skip(2)
        record = dict(kind="character", action=action, target=target, parameter1=parameter1, parameter2=parameter2)
    elif key == _DISARMED:
        record = dict(kind="disarmed")
    else:
        record = _inventory(reader)

    if reader.remaining:
        raise ValueError(f"Unconsumed bytes after N3 key {key:#010x}: {reader.remaining}")
    record["identity"] = identity
    record["pass_on"] = pass_on
    return record
