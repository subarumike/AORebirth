namespace AORebirth.Database.Domain.Characters
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Globalization;
    using System.Linq;
    using System.Text;
    using AORebirth.Interfaces.Persistence.Characters;
    using SmokeLounge.AOtomation.Messaging.GameData;

    public sealed partial class MySqlCharacterPersistenceDao
    {
        internal const string ItemColumns = "InstanceId,ContainerType,ContainerInstance,ContainerPlacement,ItemType,LowId,HighId,Quality,StackCount,Source,ExpiresAtUtcTicks";

        public IList<PersistedItemData> LoadCarriedItems(int characterId)
        {
            if (characterId <= 0) return new List<PersistedItemData>();
            // A reconnect must see a sealed mission grant already holding this character's lock.
            return Transaction((connection, transaction) =>
            {
                QueryWithin(connection, transaction, "SELECT Id FROM characters WHERE Id=@Id FOR UPDATE",
                    row => row.GetInt32(0), "@Id", characterId);
                var carried = QueryWithin(connection, transaction,
                    "SELECT " + ItemColumns + " FROM item_instances WHERE ContainerInstance=@Id AND ContainerType IN ("
                + (int)IdentityType.Inventory + "," + (int)IdentityType.WeaponPage + "," + (int)IdentityType.ArmorPage + ","
                + (int)IdentityType.ImplantPage + "," + (int)IdentityType.SocialPage + "," + (int)IdentityType.OverflowWindow + ")",
                    ReadItem, "@Id", characterId);

                // Retire offline expirations before publishing equipment or making a unique slot reusable.
                long now = DateTime.UtcNow.Ticks;
                for (int index = carried.Count - 1; index >= 0; index--)
                {
                    var row = carried[index];
                    if (!row.ExpiresAtUtcTicks.HasValue || row.ExpiresAtUtcTicks.Value > now) continue;
                    if (Execute(connection, transaction, "UPDATE item_instances SET ContainerType=@None,ContainerPlacement=InstanceId "
                        + "WHERE InstanceId=@Item AND ContainerInstance=@Owner AND ContainerType=@Type AND ExpiresAtUtcTicks<=@Now",
                        "@None", (int)IdentityType.None, "@Item", row.InstanceId, "@Owner", characterId,
                        "@Type", row.ContainerType, "@Now", now) != 1)
                        throw new InvalidOperationException("Expired inventory item changed during character load.");
                    carried.RemoveAt(index);
                }
                return carried;
            });
        }

        public IList<PersistedItemData> LoadBankItems(int characterId) { return LoadItems((int)IdentityType.BankByRef, characterId); }
        public IList<PersistedItemData> LoadContainerItems(int containerInstanceId) { return LoadItems((int)IdentityType.Container, containerInstanceId); }

        public IList<PersistedItemData> LoadContainerItems(IList<int> containerInstanceIds)
        {
            if (containerInstanceIds == null) throw new ArgumentNullException(nameof(containerInstanceIds));
            var ids = new List<int>();
            foreach (int id in containerInstanceIds) if (id > 0 && !ids.Contains(id)) ids.Add(id);
            if (ids.Count == 0) return new List<PersistedItemData>();
            if (ids.Count == 1) return LoadItems((int)IdentityType.Container, ids[0]);

            // One IN (...) query with a parameter per id; ids never reach the SQL text.
            var sql = new StringBuilder("SELECT " + ItemColumns + " FROM item_instances WHERE ContainerType=@Type AND ContainerInstance IN (");
            var parameters = new List<object> { "@Type", (int)IdentityType.Container };
            for (int i = 0; i < ids.Count; i++)
            {
                string name = "@Id" + i.ToString(CultureInfo.InvariantCulture);
                sql.Append(i == 0 ? name : "," + name);
                parameters.Add(name);
                parameters.Add(ids[i]);
            }
            sql.Append(')');
            return Query(sql.ToString(), ReadItem, parameters.ToArray());
        }

        private IList<PersistedItemData> LoadItems(int type, int instance)
        {
            if (instance <= 0) return new List<PersistedItemData>();
            return Query("SELECT " + ItemColumns + " FROM item_instances WHERE ContainerType=@Type AND ContainerInstance=@Id",
                ReadItem, "@Type", type, "@Id", instance);
        }

        internal static PersistedItemData ReadItem(IDataRecord r)
        {
            return new PersistedItemData { InstanceId = r.GetInt32(0), ContainerType = r.GetInt32(1),
                ContainerInstance = r.GetInt32(2), ContainerPlacement = r.GetInt32(3), ItemType = r.GetInt32(4),
                LowId = r.GetInt32(5), HighId = r.GetInt32(6), Quality = r.GetInt32(7), StackCount = r.GetInt32(8), Source = r.GetInt32(9),
                ExpiresAtUtcTicks = r.IsDBNull(10) ? (long?)null : r.GetInt64(10) };
        }

        public int LeaseItemInstanceIds(int count)
        {
            if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
            return Transaction((c, t) =>
            {
                if (Execute(c, t, "UPDATE item_instance_id_sequence SET NextInstanceId=LAST_INSERT_ID(NextInstanceId)+@Count WHERE Id=1",
                    "@Count", count) == 0) throw new InvalidOperationException("item_instance_id_sequence row Id=1 is missing; apply SqlTables/migrations.");
                using (var command = Command(c, t, "SELECT LAST_INSERT_ID()"))
                {
                    object result = command.ExecuteScalar();
                    if (result == null || result is DBNull) throw new InvalidOperationException("LeaseInstanceIdBlock could not read LAST_INSERT_ID().");
                    int start = Convert.ToInt32(result, CultureInfo.InvariantCulture);
                    if (start <= 0) throw new InvalidOperationException("LeaseInstanceIdBlock returned a non-positive start.");
                    return start;
                }
            });
        }

        public void InsertItem(PersistedItemData item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            Transaction((c, t) => { WriteItem(c, t, item); return 0; });
        }

        public void UpdateItemLocation(ItemLocationData location)
        {
            if (location == null) throw new ArgumentNullException(nameof(location));
            Transaction((c, t) => { WriteItemLocation(c, t, location, location.ContainerPlacement); return 0; });
        }

        public void SaveItemLocations(IList<PersistedItemData> inserts, IList<ItemLocationData> locations)
        {
            if (inserts == null) throw new ArgumentNullException(nameof(inserts));
            if (locations == null) throw new ArgumentNullException(nameof(locations));
            if (inserts.Count == 0 && locations.Count == 0) return;
            Transaction((c, t) => { WriteItems(c, t, inserts, locations); return 0; });
        }

        internal static void WriteItem(IDbConnection c, IDbTransaction t, PersistedItemData v)
        {
            if (v.InstanceId <= 0) throw new ArgumentOutOfRangeException(nameof(v), "Insert requires a pre-allocated InstanceId.");
            Execute(c, t, "INSERT INTO item_instances (" + ItemColumns + ") VALUES (@Id,@Type,@Owner,@Slot,@ItemType,@Low,@High,@Quality,@Count,@Source,@Expiry)",
                "@Id", v.InstanceId, "@Type", v.ContainerType, "@Owner", v.ContainerInstance, "@Slot", v.ContainerPlacement,
                "@ItemType", v.ItemType, "@Low", v.LowId, "@High", v.HighId, "@Quality", v.Quality, "@Count", v.StackCount, "@Source", (byte)v.Source,
                "@Expiry", (object)v.ExpiresAtUtcTicks ?? DBNull.Value);
        }

        private static void WriteItemLocation(IDbConnection c, IDbTransaction t, ItemLocationData v, int placement)
        {
            if (v.InstanceId <= 0) throw new ArgumentOutOfRangeException(nameof(v));
            if (v.StackCount.HasValue && v.StackCount.Value <= 0) throw new ArgumentOutOfRangeException(nameof(v), "Stored counts must remain positive, including retired rows.");
            if (Execute(c, t, "UPDATE item_instances SET ContainerType=@Type,ContainerInstance=@Owner,ContainerPlacement=@Slot,StackCount=COALESCE(@Count,StackCount) WHERE InstanceId=@Id",
                "@Type", v.ContainerType, "@Owner", v.ContainerInstance, "@Slot", placement, "@Count", (object)v.StackCount ?? DBNull.Value, "@Id", v.InstanceId) == 0)
                throw new InvalidOperationException("UpdateLocations found no row for InstanceId=" + v.InstanceId);
        }

        private static void WriteItems(IDbConnection c, IDbTransaction t, IList<PersistedItemData> inserts, IList<ItemLocationData> locations)
        {
            // Preserve the existing unique-slot-safe ordering, including insert into a vacated slot.
            for (int i = 0; i < locations.Count; i++) WriteItemLocation(c, t, locations[i], -(i + 1));
            foreach (var item in inserts) WriteItem(c, t, item);
            foreach (var location in locations) WriteItemLocation(c, t, location, location.ContainerPlacement);
        }

        private static void AssertExpectedSources(IDbConnection c, IDbTransaction t, CharacterInventoryMutationData mutation)
        {
            if (mutation.ExpectedSources == null)
                throw new ArgumentNullException(nameof(mutation.ExpectedSources));
            if (mutation.ExpectedSources.Any(v => v == null || v.InstanceId <= 0 || v.ContainerInstance <= 0
                    || v.ContainerPlacement < 0 || v.StackCount <= 0
                    || mutation.Locations.Count(location => location.InstanceId == v.InstanceId) != 1
                    || mutation.Inserts.Any(item => item.InstanceId == v.InstanceId))
                || mutation.ExpectedSources.Select(v => v.InstanceId).Distinct().Count() != mutation.ExpectedSources.Count)
                throw new ArgumentException("Expected inventory sources must identify distinct existing rows being relocated.");

            // Validate before unique-slot staging and retain the row locks until all destinations commit.
            foreach (PersistedItemData source in mutation.ExpectedSources.OrderBy(v => v.InstanceId))
            {
                using (var command = Command(c, t,
                    "SELECT InstanceId FROM item_instances WHERE InstanceId=@Id AND ContainerType=@Type AND ContainerInstance=@Owner "
                    + "AND ContainerPlacement=@Slot AND ItemType=@ItemType AND LowId=@Low AND HighId=@High "
                    + "AND Quality=@Quality AND StackCount=@Count AND Source=@Source FOR UPDATE",
                    "@Id", source.InstanceId, "@Type", source.ContainerType, "@Owner", source.ContainerInstance,
                    "@Slot", source.ContainerPlacement, "@ItemType", source.ItemType, "@Low", source.LowId,
                    "@High", source.HighId, "@Quality", source.Quality, "@Count", source.StackCount, "@Source", source.Source))
                {
                    if (command.ExecuteScalar() == null)
                        throw new InvalidOperationException("The shared container item was moved or changed before the transfer could commit.");
                }
            }
        }

        private static void WriteStacks(IDbConnection c, IDbTransaction t, IList<ItemStackData> stacks)
        {
            foreach (var stack in stacks)
            {
                if (stack.InstanceId <= 0 || stack.ExpectedCount <= 0 || stack.FinalCount <= 0) throw new ArgumentOutOfRangeException(nameof(stacks));
                if (Execute(c, t, "UPDATE item_instances SET StackCount=@Final WHERE InstanceId=@Id AND StackCount=@Expected",
                    "@Final", stack.FinalCount, "@Id", stack.InstanceId, "@Expected", stack.ExpectedCount) != 1)
                    throw new InvalidOperationException("Inventory stack changed before the operation could commit.");
            }
        }

        private static void WriteQualities(IDbConnection c, IDbTransaction t, IList<ItemQualityData> qualities)
        {
            foreach (var quality in qualities)
            {
                if (quality.InstanceId <= 0 || quality.ExpectedQuality <= 0 || quality.FinalQuality <= 0) throw new ArgumentOutOfRangeException(nameof(qualities));
                if (Execute(c, t, "UPDATE item_instances SET Quality=@Final WHERE InstanceId=@Id AND Quality=@Expected",
                    "@Final", quality.FinalQuality, "@Id", quality.InstanceId, "@Expected", quality.ExpectedQuality) != 1)
                    throw new InvalidOperationException("Item quality changed before the operation could commit.");
            }
        }

        private static void AssertContainersEmpty(IDbConnection c, IDbTransaction t, IList<int> containers)
        {
            foreach (int id in containers)
            {
                if (id <= 0) throw new InvalidOperationException("Invalid container retirement identity.");
                using (var command = Command(c, t, "SELECT InstanceId FROM item_instances WHERE ContainerType=@Type AND ContainerInstance=@Id LIMIT 1 FOR UPDATE",
                    "@Type", (int)IdentityType.Container, "@Id", id))
                    if (command.ExecuteScalar() != null) throw new InvalidOperationException("Cannot retire a nonempty item container.");
            }
        }
    }
}
