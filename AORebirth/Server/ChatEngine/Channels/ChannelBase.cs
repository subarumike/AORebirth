#region License

// Copyright (c) 2005-2014, CellAO Team
// 
// 
// All rights reserved.
// 
// 
// Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:
// 
// 
//     * Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.
//     * Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following disclaimer in the documentation and/or other materials provided with the distribution.
//     * Neither the name of the CellAO Team nor the names of its contributors may be used to endorse or promote products derived from this software without specific prior written permission.
// 
// 
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
// "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
// LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
// A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR
// CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL,
// EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO,
// PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR
// PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF
// LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING
// NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
// SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
// 

#endregion

namespace ChatEngine.Channels
{
    #region Usings ...

    using System.Collections.Generic;

    using Cell.Core;

    using ChatEngine.CoreClient;
    using ChatEngine.Packets;

    #endregion

    /// <summary>
    /// </summary>
    public class ChannelBase
    {
        #region Fields

        /// <summary>
        /// </summary>
        public string ChannelName;

        /// <summary>
        /// </summary>
        public ChannelFlags channelFlags;

        /// <summary>
        /// </summary>
        private readonly HashSet<IClient> clients = new HashSet<IClient>();

        #endregion

        #region Constructors and Destructors

        /// <summary>
        /// </summary>
        /// <param name="flags">
        /// </param>
        /// <param name="type">
        /// </param>
        /// <param name="id">
        /// </param>
        /// <param name="name">
        /// </param>
        public ChannelBase(ChannelFlags flags, ChannelType type, uint id, string name = "")
        {
            this.channelFlags = flags;
            this.channelType = type;
            this.ChannelId = id;
            this.ChannelName = name;
        }

        #endregion

        #region Delegates

        /// <summary>
        /// </summary>
        /// <param name="playerName">
        /// </param>
        /// <param name="text">
        /// </param>
        #if AOREBIRTH_LINUX
        [System.Serializable]
        #endif
        public delegate void ChannelMessageEvent(object sender, ChannelMessageEventArgs e);

        /// <summary>
        /// </summary>
        /// <param name="playerName">
        /// </param>
        #if AOREBIRTH_LINUX
        [System.Serializable]
        #endif
        public delegate void ClientJoinEvent(object sender, ClientJoinEventArgs e);

        #endregion

        #region Public Events

        /// <summary>
        /// </summary>
        public event ChannelMessageEvent OnChannelMessage;

        /// <summary>
        /// </summary>
        public event ClientJoinEvent OnClientJoinChannel;

        /// <summary>
        /// </summary>
        public event ClientJoinEvent OnClientLeaveChannel;

        #endregion

        #region Public Properties

        internal IClient[] SnapshotConnectedClients()
        {
            lock (this.clients)
            {
                var snapshot = new IClient[this.clients.Count];
                this.clients.CopyTo(snapshot);
                return snapshot;
            }
        }

        protected void RefreshChannelName(string name)
        {
            byte[] packet;
            IClient[] recipients;
            lock (this.clients)
            {
                if (this.ChannelName == name)
                    return;

                this.ChannelName = name;
                packet = ChannelJoin.Create(this, new byte[] { 0x00, 0x00 });
                recipients = this.SnapshotConnectedClients();
            }

            foreach (IClient client in recipients)
            {
                client.Send(packet);
            }
        }

        /// <summary>
        /// </summary>
        public virtual uint ChannelId { get; private set; }

        /// <summary>
        /// </summary>
        public virtual ChannelType channelType { get; private set; }

        #endregion

        #region Public Methods and Operators

        /// <summary>
        /// </summary>
        /// <param name="client">
        /// </param>
        /// <returns>
        /// </returns>
        public virtual bool AddClient(IClient client)
        {
            lock (this.clients)
            {
                if (!this.clients.Contains(client))
                {
                    this.clients.Add(client);
                    ((Client)client).Channels.Add(this);
                    if (this.OnClientJoinChannel != null)
                    {
                        this.OnClientJoinChannel(
                            this,
                            new ClientJoinEventArgs() { PlayerName = ((Client)client).Character.characterName });
                    }

                    byte[] channelJoinPacket = ChannelJoin.Create(this, new byte[] { 0x00, 0x00 });
                    client.Send(channelJoinPacket);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// </summary>
        /// <param name="sourceClient">
        /// </param>
        /// <param name="text">
        /// </param>
        /// <param name="blob">
        /// </param>
        public void ChannelMessage(Client sourceClient, string text, string blob = "")
        {
            byte[] channelMessageBytes = Packets.ChannelMessage.Create(
                this,
                sourceClient.Character.CharacterId,
                text,
                blob);
            foreach (IClient client in this.clients)
            {
                client.Send(channelMessageBytes);
            }

            if (this.OnChannelMessage != null)
            {
                this.OnChannelMessage(
                    this,
                    new ChannelMessageEventArgs() { PlayerName = sourceClient.Character.characterName, Text = text });
            }
        }

        /// <summary>
        /// Delivers a first-party bot message without constructing a player character or client session.
        /// The bot wire id is an isolated ChatEngine protocol adapter identity.
        /// </summary>
        internal void BotMessage(uint botWireId, string botName, string text)
        {
            this.BotMessage(botWireId, botName, text, this.channelType, this.ChannelId);
        }

        /// <summary>
        /// Delivers a server notice to this channel's members while using another client-visible channel header.
        /// Organization notices use the captured Admin/1 header, displayed by the client as "Org Msg".
        /// </summary>
        internal void BotMessage(uint botWireId, string botName, string text, ChannelType wireChannelType, uint wireChannelId, IClient excluded = null)
        {
            IClient[] recipients;
            lock (this.clients)
            {
                recipients = new IClient[this.clients.Count];
                this.clients.CopyTo(recipients);
            }

            byte[] message = wireChannelType == this.channelType
                ? Packets.ChannelMessage.Create(wireChannelType, wireChannelId, botWireId, text ?? string.Empty, string.Empty)
                : Packets.ChannelMessage.CreateNotice(wireChannelType, wireChannelId, botWireId, text ?? string.Empty);
            foreach (IClient recipient in recipients)
            {
                if (excluded != null && ReferenceEquals(recipient, excluded))
                {
                    continue;
                }

                Client client = (Client)recipient;
                // Wire id 0 is "no sender" (captured Org Msg lines): there is no name to look up.
                if (botWireId != 0 && !client.KnownClients.Contains(botWireId))
                {
                    client.Send(NameLookupResult.Create(botWireId, botName ?? "AORebirth Bot"));
                    client.KnownClients.Add(botWireId);
                }

                client.Send(message);
            }
        }

        /// <summary>
        /// </summary>
        public void CloseChannel()
        {
            foreach (IClient client in this.clients)
            {
                // TODO: Send feedback to client
            }

            this.clients.Clear();
        }

        /// <summary>
        /// </summary>
        /// <param name="client">
        /// </param>
        /// <returns>
        /// </returns>
        public bool RemoveClient(IClient client)
        {
            lock (this.clients)
            {
                if (!this.clients.Remove(client))
                    return false;

                if (this.OnClientLeaveChannel != null)
                {
                    this.OnClientLeaveChannel(
                        this,
                        new ClientJoinEventArgs() { PlayerName = ((Client)client).Character.characterName });
                }

                // TODO: Send feedback to client
                return true;
            }
        }

        #endregion

        #region Methods
        #endregion
    }
}
