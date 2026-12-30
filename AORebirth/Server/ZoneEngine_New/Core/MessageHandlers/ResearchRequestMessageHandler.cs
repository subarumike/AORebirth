namespace ZoneEngine_New.Core.MessageHandlers;

using System;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Network;

public sealed class ResearchRequestMessageHandler : IMessageHandler<ResearchRequestMessage>
{
    public Type MessageBodyType => typeof(ResearchRequestMessage);

    public void Handle(MessageBody body, IZoneSession session) => Handle((ResearchRequestMessage)body, session);

    public void Handle(ResearchRequestMessage message, IZoneSession session)
    {
        if (session.State != SessionState.InPlay || session.Player is not { } player
            || !ReferenceEquals(player.Session, session) || message.Identity != player.Identity
            || player.Playfield is not { } playfield || !playfield.IsAuthoritativePlayer(player))
            return;

        session.Send(Player.BuildGlobalResearchUpdate());
    }
}
