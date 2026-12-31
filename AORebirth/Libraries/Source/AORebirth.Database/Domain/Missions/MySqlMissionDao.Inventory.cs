namespace AORebirth.Database.Domain.Missions
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using AORebirth.Interfaces.Persistence.Missions;
    using Dapper;

    public sealed partial class MySqlMissionDao
    {
        private sealed partial class MySqlMissionDaoTransaction : IMissionInventoryMutationTransaction
        {
            private const int MainInventoryType = 0x68;
            private const int OverflowWindowType = 0x6E;

            public void ApplyInventoryMutation(
                IReadOnlyList<MissionItemInstanceData> grants,
                IReadOnlyList<MissionItemInstanceData> consumed)
            {
                this.EnsureActive();
                try
                {
                    // Authored grants use the same main-then-overflow plan as quest completion.
                    this.ApplyInventoryMutationCore(grants, consumed, allowOverflowGrants: true);
                }
                catch
                {
                    this.failed = true;
                    throw;
                }
            }

            public void RetireNpcTradeOffer(MissionItemInstanceData offered)
            {
                this.EnsureActive();
                try
                {
                    if (offered == null || offered.InstanceId <= 0 || offered.ContainerType != OverflowWindowType
                        || offered.ContainerInstance != this.CharacterId || offered.ContainerPlacement != offered.InstanceId
                        || offered.LowId <= 0 || offered.HighId <= 0 || offered.Quality <= 0 || offered.StackCount != 1)
                        throw new ArgumentException("NPC trade retirement requires the exact parked row for one owned item.", nameof(offered));

                    this.RequireNoItemContents(offered);
                    RetireExactItemRow(this.connection, this.transaction, offered);
                }
                catch (InvalidOperationException conflict)
                {
                    this.failed = true;
                    throw new MissionOfferConflictException(conflict);
                }
                catch
                {
                    this.failed = true;
                    throw;
                }
            }

            private void ApplyInventoryMutationCore(
                IReadOnlyList<MissionItemInstanceData> grants,
                IReadOnlyList<MissionItemInstanceData> consumed,
                bool allowOverflowGrants = false)
            {
                if (grants == null || consumed == null) throw new ArgumentNullException("inventoryPlan");
                if (grants.Concat(consumed).Any(item => item == null || item.InstanceId <= 0
                    || item.ContainerInstance != this.CharacterId
                    || item.ContainerPlacement < 0 || item.StackCount <= 0)
                    || consumed.Any(item => item.ContainerType != MainInventoryType)
                    || grants.Any(item => item.ContainerType != MainInventoryType
                        && !(allowOverflowGrants && item.ContainerType == OverflowWindowType))
                    || grants.Concat(consumed).Select(item => item.InstanceId).Distinct().Count() != grants.Count + consumed.Count)
                    throw new ArgumentException("Authored inventory mutation requires distinct exact owned rows in the permitted pages.");

                // Runtime rejects bag use, and the durable boundary also rejects any surviving
                // child row (including unhydrated content). 0xC749 is IdentityType.Container.
                // The owner transaction's repeatable-read range lock prevents orphaning races.
                foreach (var item in consumed)
                {
                    this.RequireNoItemContents(item);
                    RetireGeneratedItem(this.connection, this.transaction, item, this.CharacterId);
                }
                foreach (var item in grants) InsertGeneratedItem(this.connection, this.transaction, item, this.CharacterId);
            }

            private void RequireNoItemContents(MissionItemInstanceData item)
            {
                if (this.connection.Query<int>(
                    "SELECT InstanceId FROM item_instances WHERE ContainerType=0xC749 AND ContainerInstance=@InstanceId LIMIT 1 FOR UPDATE",
                    new { item.InstanceId }, this.transaction).Any())
                    throw new InvalidOperationException("Authored item retirement would orphan container contents.");
            }
        }
    }
}
