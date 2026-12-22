namespace ZoneEngine_New.Core.Quests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Network;

// Investigation 024, Gamecode +acfde -> +56cdd -> +458bb. FullUpdate appends even when
// notify is false. Track what this connection published, never durable mission ownership.
internal static class QuestJournalPublication
{
    enum Entry { Published, ReplaceOnRestore }

    // A zone transfer keeps the player but may replace the connection. Keep the last
    // published set available for that handoff without keeping a closed transport alive.
    sealed class State
    {
        internal WeakReference<IZoneSession>? Session;
        internal readonly Dictionary<int, Entry> Entries = new();

        internal bool Owns(IZoneSession session) =>
            Session != null && Session.TryGetTarget(out var current) && ReferenceEquals(current, session);
    }

    static readonly ConditionalWeakTable<Player, State> Published = new();

    // Native journal survival is unknown. Defer removal until an active entry is
    // actually replayed so completion and expiry can still address the old entry.
    internal static void PrepareForReload(Player player, IZoneSession session)
    {
        if (!ReferenceEquals(player.Session, session) || !ReferenceEquals(session.Player, player)
            || session.IsClosed || !Published.TryGetValue(player, out var active))
            return;

        lock (active)
        {
            active.Session = new WeakReference<IZoneSession>(session);
            foreach (int instance in active.Entries.Keys.ToArray())
                active.Entries[instance] = Entry.ReplaceOnRestore;
        }
    }

    internal static bool Send(Player player, int instance, Action publish)
    {
        if (player.Session is not { IsClosed: false } session
            || session.Player is { } owner && !ReferenceEquals(owner, player))
            return false;

        var active = Published.GetOrCreateValue(player);
        bool replace;
        lock (active)
        {
            if (!active.Owns(session))
            {
                // A new login without a zone handoff starts with no publications.
                active.Session = new WeakReference<IZoneSession>(session);
                active.Entries.Clear();
            }
            replace = active.Entries.TryGetValue(instance, out var current);
            if (replace && current == Entry.Published)
                return false;
            active.Entries[instance] = Entry.Published;
        }

        try
        {
            if (replace)
            {
                session.Send(QuestJournal.DeleteMessage(player, instance));
            }
            publish();
            return true;
        }
        catch
        {
            lock (active)
            {
                if (active.Owns(session))
                {
                    if (replace)
                        active.Entries[instance] = Entry.ReplaceOnRestore;
                    else
                        active.Entries.Remove(instance);
                }
            }
            throw;
        }
    }

    internal static void Removed(Player player, int instance)
    {
        if (player.Session is not { } session || !Published.TryGetValue(player, out var active))
            return;

        lock (active)
        {
            if (active.Owns(session))
                active.Entries.Remove(instance);
        }
    }
}
