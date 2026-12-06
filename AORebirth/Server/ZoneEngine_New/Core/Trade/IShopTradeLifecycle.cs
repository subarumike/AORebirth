namespace ZoneEngine_New.Core.Trade
{
    using ZoneEngine_New.Core.Entities;

    internal interface IShopTradeLifecycle
    {
        void CloseMachine(VendingMachine machine, string reason);
    }
}
