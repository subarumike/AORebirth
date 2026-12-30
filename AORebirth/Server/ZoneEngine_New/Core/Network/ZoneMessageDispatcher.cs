namespace ZoneEngine_New.Core.Network
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;

    using ZoneEngine_New.Core.Logging;
    using ZoneEngine_New.Core.MessageHandlers;
    using ZoneEngine_New.Core.Playfield;

    /// <summary>
    /// Routes parsed inbound messages to connection handlers or playfield inbound queues.
    /// Does not mutate game state.
    /// </summary>
    public sealed class ZoneMessageDispatcher
    {
        private static readonly HashSet<Type> ConnectionScoped = [typeof(ZoneLoginMessage)];

        private readonly ZoneLoginHandler _login;
        private readonly IZoneLogger _logger;

        public ZoneMessageDispatcher(ZoneLoginHandler login, IZoneLogger logger)
        {
            ArgumentNullException.ThrowIfNull(login);
            ArgumentNullException.ThrowIfNull(logger);

            _login = login;
            _logger = logger;
        }

        public void Dispatch(Message message, IZoneSession session) => Dispatch(message, session, 0);

        /// <param name="receivedAt">When the receive loop read it; module events the message causes carry it.</param>
        public void Dispatch(Message message, IZoneSession session, long receivedAt)
        {
            if (message?.Body == null)
                return;

            MessageBody body = message.Body;
            if (ConnectionScoped.Contains(body.GetType()))
            {
                var login = (ZoneLoginMessage)body;
                if (message.Header == null || message.Header.Size != 32 || message.Header.Sender != login.CharacterId || message.Header.Receiver != 2)
                {
                    _logger.Warn("Zone admission rejected: reason=invalid_handoff_envelope");
                    session.Close();
                    return;
                }
                _login.HandleAsync(body, session);
                return;
            }

            // The client can answer its own spawn before FullCharacter finishes sending. Queue that
            // handshake behind the arrival work. The handler rechecks InPlay and ownership before sync.
            var state = session.State;
            var player = session.Player;
            bool earlyAck = state == SessionState.SpawnReady && body is CharInPlayMessage ack
                && player != null && ack.Identity == player.Identity;
            if ((state != SessionState.InPlay && !earlyAck) || player?.Playfield is not Playfield playfield)
            {
                _logger.Warn(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Dropped inbound {0}: state={1} hasPlayer={2} hasPlayfield={3}",
                        body.GetType().Name,
                        session.State,
                        session.Player != null,
                        session.Player?.Playfield != null));
                return;
            }

            playfield.TryEnqueue(
                new GameplayInboundItem
                {
                    Session = session,
                    Body = body,
                    ReceivedAt = receivedAt
                });
        }
    }
}
