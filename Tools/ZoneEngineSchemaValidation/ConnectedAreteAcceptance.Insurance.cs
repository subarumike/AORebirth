using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class ConnectedAreteJourney
    {
        public Vector3 ThroughInsuranceSave()
        {
            CompleteConnectedRex(client, player, navigation, connection, inventory, this);
            var saved = FundAreteSavePoint();
            Identity patrick = Open("Patrick Sun", "OFTP");
            Answer(patrick, "I saved", "begin the demonstration");
            WaitActive("A7P0");
            Close(patrick);
            return saved;
        }

        Vector3 FundAreteSavePoint()
        {
            Walk(new Vector3(3609.1f, 52.3f, 786.8f));
            Approach(SpawnCoordinates("ICIM").Single());
            Identity patrick = Open("Patrick Sun", "OFTP");
            Answer(patrick, "insurance scanner work");
            WaitActive("IT50");
            Close(patrick);
            var (scanner, location) = NativeObject(300813);
            Approach(location);
            long cash = Stat(CharacterStat.Cash);
            long fee = Stat(CharacterStat.Level) * 100;
            Require(cash >= fee && fee > 0, "arete-insurance-funded-by-gameplay");
            SendChestUse(client, scanner, Owner);
            WaitActive("A7PR");
            Until(() => Stat(CharacterStat.Cash) == cash - fee && Stat(CharacterStat.ResurrectDest) == AretePlayfield,
                "arete-network-insurance-fee-and-save");
            var saved = StoredSaveCoordinates();
            Require(DistanceSquared(saved, Position) < 2f, "arete-insurance-saves-current-coordinates");
            Console.WriteLine($"CONNECTED_ARETE_INSURANCE_SAVE=PASS PROFESSION={player.Profession} FEE={fee} FIELD={AretePlayfield}");
            return saved;
        }

        Vector3 StoredSaveCoordinates() => new(Stat(CharacterStat.SavePointX) / 100f,
            Stat(CharacterStat.SavePointY) / 100f, Stat(CharacterStat.SavePointZ) / 100f);

        T RetryFromInsurance<T>(Vector3? save, Func<T> objective, Action observeRecovery, int maxRecoveries = 1)
        {
            insuredPosition = save;
            try
            {
                for (int recoveries = 0; ; recoveries++)
                {
                    try
                    {
                        return objective();
                    }
                    catch (FixtureFailure) when (recoveredAtScanner && recoveries < maxRecoveries)
                    {
                        int first = client.Received.Count;
                        client.Wait<CharacterActionMessage>(message => message.Identity == Actor
                            && message.Action == CharacterActionType.DeathRespawn);
                        // The same-playfield arrival publishes the fresh self update before DeathRespawn.
                        var self = client.Received.Skip(first).OfType<SimpleCharFullUpdateMessage>()
                            .LastOrDefault(message => message.Identity == Actor);
                        Require(self is not null && self.Health > self.HealthDamage, "arete-respawn-self-vitals");
                        maxHealth = self!.Health;
                        health = self.Health - self.HealthDamage;
                        recoveredAtScanner = false;
                        observeRecovery();
                    }
                }
            }
            finally
            {
                insuredPosition = null;
                recoveredAtScanner = false;
            }
        }

        public void ObservePatrickDeathAndRecovery(Vector3 saved)
        {
            WaitActive("A7P0");
            Require(Stat(CharacterStat.ResurrectDest) == AretePlayfield && State("B18F") == QuestState.Active,
                "arete-insurance-restore-preserves-saved-point-and-story");
            // Patrick's data-authored timer is two minutes of real server time.
            for (int interval = 0; interval < 4; interval++)
                ObserveIdle(TimeSpan.FromSeconds(30));
            var patrol = Open("Patrick Sun", "OFTP");
            Answer(patrol, "ready for the knockout");
            var respawn = client.Wait<N3TeleportMessage>(hop => hop.Identity == Actor
                && DistanceSquared(new Vector3(hop.Destination.X, hop.Destination.Y, hop.Destination.Z), saved) < 2f,
                TimeSpan.FromSeconds(90), trace: false);
            var death = client.Received.OfType<CharacterActionMessage>().LastOrDefault(message => message.Identity == Actor
                && message.Action == CharacterActionType.DeathRespawn)
                ?? client.Wait<CharacterActionMessage>(message => message.Identity == Actor && message.Action == CharacterActionType.DeathRespawn);
            Require(death.Identity == Actor && respawn.Identity == Actor, "arete-insurance-death-and-respawn-messages");
            Position = new Vector3(respawn.Destination.X, respawn.Destination.Y, respawn.Destination.Z);
            Close(patrol);
            Identity patrick = Open("Patrick Sun", "OFTP");
            Answer(patrick, "returned to the scanner");
            Until(() => State("A7PR") == QuestState.Completed && Held(303993) == 1, "arete-insurance-belt-award");
            Require(State("B18F") == QuestState.Active, "arete-insurance-recovery-preserves-story");
            Close(patrick);
            Console.WriteLine($"CONNECTED_ARETE_INSURANCE_RESPAWN=PASS PROFESSION={player.Profession} SAVED_COORDINATES=PASS STORY=UNCHANGED");
        }

    }
}
