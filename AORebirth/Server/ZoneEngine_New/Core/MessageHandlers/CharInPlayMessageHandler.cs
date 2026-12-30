namespace ZoneEngine_New.Core.MessageHandlers
{
    using System;

    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Playfield.Locality;

    public sealed class CharInPlayMessageHandler : IMessageHandler<CharInPlayMessage>
    {
        public Type MessageBodyType => typeof(CharInPlayMessage);

        public void Handle(MessageBody body, IZoneSession session)
        {
            Handle((CharInPlayMessage)body, session);
        }

        public void Handle(CharInPlayMessage message, IZoneSession session)
        {
            ArgumentNullException.ThrowIfNull(message);
            ArgumentNullException.ThrowIfNull(session);

            if (session.State != SessionState.InPlay || session.Player is not Player player
                || !ReferenceEquals(player.Session, session) || message.Identity != player.Identity
                || player.Playfield is not { } playfield || !playfield.IsAuthoritativePlayer(player)
                || player.ClientInPlay)
                return;

            // Acknowledge the controlled actor directly. Other clients get activation only
            // from the tracked snapshot that introduced this character to that observer.
            player.MarkClientInPlay(DateTime.UtcNow);
            // Retail entry publishes all three sides immediately before acknowledging CharInPlay.
            session.Send(Player.BuildGlobalResearchUpdate());
            session.Send(new CharInPlayMessage { Identity = player.Identity, Unknown = 0x00 });
            playfield.GetRequiredService<PlayfieldLocality>().AcknowledgePlayerVisibility(player, session);
        }
    }
}
