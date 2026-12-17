namespace AORebirth.Tools.RDBDataExtractor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.Json;
    using AODB;
    using AORebirth.Core.GameData;
    using StbImageWriteSharp;

    internal static class SelfTests
    {
        internal static bool Run()
        {
            TestChgaPngWriter();
            TestHashHelper();
            TestPlayfieldMetaDataContract();
            TestDistrictAndSpawnContracts();
            TestPlayfieldDatFileNames();
            TestWaterDatFraming();
            TestItemsDatFileName();
            TestTextExport();
            TestItemsDatDynelTypeRoundTrip();
            TestRecoveredItemPrograms();
            TestCollisionDatFraming();
            TestSurfacesDatFraming();
            Console.WriteLine("RDBDataExtractor self-test PASS");
            return true;
        }

        private static void TestSurfacesDatFraming()
        {
            List<PlayfieldSurfaceEntry> entries = new List<PlayfieldSurfaceEntry>
            {
                new PlayfieldSurfaceEntry(1, new byte[] { 1, 2, 3 }),
                new PlayfieldSurfaceEntry(4242, new byte[0]),
                new PlayfieldSurfaceEntry(65535, new byte[] { 9 }),
            };

            List<PlayfieldSurfaceEntry> parsed = PlayfieldSurfacesDat.Parse(
                PlayfieldSurfacesDat.Build(entries));
            if (parsed.Count != entries.Count)
            {
                throw new InvalidOperationException(
                    "Surfaces.dat round trip lost entries: " + parsed.Count);
            }

            for (int i = 0; i < entries.Count; i++)
            {
                if (parsed[i].CellId != entries[i].CellId
                    || parsed[i].Payload.Length != entries[i].Payload.Length)
                {
                    throw new InvalidOperationException(
                        "Surfaces.dat round trip corrupted entry " + i + ".");
                }
            }

            if (PlayfieldSurfacesDat.Parse(
                    PlayfieldSurfacesDat.Build(new List<PlayfieldSurfaceEntry>())).Count != 0)
            {
                throw new InvalidOperationException(
                    "Surfaces.dat round trip of an empty list was not empty.");
            }
        }

        private static void TestChgaPngWriter()
        {
            ushort[] pixels = new ushort[]
            {
                0,
                255,
                256,
                65535,
            };
            string path = Path.Combine(Path.GetTempPath(), "rdbdataextractor-chga-selftest.png");
            try
            {
                HeightmapPngWriter.WriteChgaPng(path, pixels, 2, 2);
                byte[] png = File.ReadAllBytes(path);
                if (png.Length < 8
                    || png[0] != 0x89
                    || png[1] != (byte)'P'
                    || png[2] != (byte)'N'
                    || png[3] != (byte)'G')
                {
                    throw new InvalidOperationException("CHGA PNG signature was invalid.");
                }
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        private static void TestHashHelper()
        {
            string hash = HashHelper.Sha256Hex(new byte[] { 1, 2, 3 });
            if (hash.Length != 64)
            {
                throw new InvalidOperationException("SHA256 hex length was invalid.");
            }
        }

        private static void TestPlayfieldMetaDataContract()
        {
            PlayfieldMetaData chunked = new PlayfieldMetaData
            {
                SchemaVersion = PlayfieldMetaData.SupportedSchemaVersion,
                RecordType = 1000009,
                TilemapResource = 100,
                Width = 51,
                Height = 51,
                TileSize = 4f,
                HeightScale = 0.2f,
                ChunkSize = 9,
                GridWidth = 7,
                BitsPerSample = 8,
                TilemapFormat = PlayfieldMetaData.ChunkedGroundFormat,
                HeightFormat = "chunkedUshortGreyAlpha",
            };

            string error;
            if (!chunked.IsValid(out error))
            {
                throw new InvalidOperationException("Chunked metadata was rejected: " + error);
            }

            int numZonesX;
            int numZonesZ;
            float cellWorldSize;
            if (!chunked.TryGetOutdoorGrid(out numZonesX, out numZonesZ, out cellWorldSize)
                || numZonesX != 5
                || numZonesZ != 5
                || cellWorldSize != PlayfieldMetaData.CellSize)
            {
                throw new InvalidOperationException("Chunked outdoor grid derivation was invalid.");
            }

            PlayfieldMetaData embedded = new PlayfieldMetaData
            {
                SchemaVersion = PlayfieldMetaData.SupportedSchemaVersion,
                RecordType = 1000009,
                TilemapResource = 1420,
                Width = 50,
                Height = 50,
                TileSize = 2f,
                HeightScale = 0.2f,
                TilemapFormat = PlayfieldMetaData.EmbeddedGroundFormat,
                HeightFormat = "embeddedPng8",
            };

            if (!embedded.IsValid(out error))
            {
                throw new InvalidOperationException("Embedded metadata was rejected: " + error);
            }

            if (embedded.TryGetOutdoorGrid(out numZonesX, out numZonesZ, out cellWorldSize))
            {
                throw new InvalidOperationException("Embedded metadata must not yield an outdoor grid.");
            }

            // Indoor / shared tilemaps live under the playfield folder id while metadata
            // records the distinct RDB tilemap resource (e.g. Playfields/324 → tilemap 310).
            const int playfieldFolderId = 324;
            PlayfieldMetaData colocated = new PlayfieldMetaData
            {
                SchemaVersion = PlayfieldMetaData.SupportedSchemaVersion,
                RecordType = 1000009,
                TilemapResource = 310,
                Width = 50,
                Height = 50,
                TileSize = 2f,
                HeightScale = 0.2f,
                TilemapFormat = PlayfieldMetaData.EmbeddedGroundFormat,
                HeightFormat = "embeddedPng8",
            };

            if (!colocated.IsValid(out error))
            {
                throw new InvalidOperationException(
                    "Co-located tilemap metadata was rejected: " + error);
            }

            if (colocated.TilemapResource == playfieldFolderId)
            {
                throw new InvalidOperationException(
                    "Co-located metadata must allow tilemapResource to differ from playfield folder id.");
            }
        }

        private static void TestDistrictAndSpawnContracts()
        {
            if (GameDataPaths.DistrictsFileName != "Districts.json"
                || GameDataPaths.RoomsFileName != "Rooms.json"
                || GameDataPaths.SpawnsFileName != "Spawns.json")
            {
                throw new InvalidOperationException("District/room/spawn file names were unexpected.");
            }

            PlayfieldDistrictsData districts = new PlayfieldDistrictsData
            {
                SchemaVersion = PlayfieldDistrictsData.SupportedSchemaVersion,
                RecordType = 1000014,
                RecordId = 4582,
                FormatVersion = 7,
                ZoneCount = 1,
                ZoneToDistrictMap = new byte[] { 0 },
                Districts = new[]
                {
                    new PlayfieldDistrictEntry
                    {
                        DistrictIndex = 0,
                        Name = "Test",
                        Centre = new float[] { 1f, 2f, 3f },
                        Stats = new ushort[0],
                        SpawnInfos = new PlayfieldDistrictSpawnInfo[0],
                        MusicPairs = new PlayfieldDistrictMusicPair[0],
                        SpawnPoints = new PlayfieldDistrictSpawnPoint[0],
                    },
                },
            };

            if (districts.Districts.Length != 1 || districts.Districts[0].Name != "Test")
            {
                throw new InvalidOperationException("Districts contract smoke check failed.");
            }

            PlayfieldSpawnsData spawns = new PlayfieldSpawnsData
            {
                SchemaVersion = PlayfieldSpawnsData.SupportedSchemaVersion,
                RecordType = 1000014,
                PlayfieldId = 4582,
                Spawns = new[]
                {
                    new PlayfieldSpawnEntry
                    {
                        DistrictIndex = 0,
                        Hash = 1,
                        HashText = "ABCD",
                        Position = new float[] { 10f, 20f, 30f },
                        AdditionalPoints = new PlayfieldRotationSpawnPoint[0],
                    },
                },
            };

            if (spawns.Spawns.Length != 1 || spawns.Spawns[0].HashText != "ABCD")
            {
                throw new InvalidOperationException("Spawns contract smoke check failed.");
            }

            PlayfieldRoomsData rooms = new PlayfieldRoomsData
            {
                SchemaVersion = PlayfieldRoomsData.SupportedSchemaVersion,
                RecordType = 1000001,
                RecordId = 127,
                Rooms = new[]
                {
                    new PlayfieldRoomEntry
                    {
                        Index = 0,
                        Flags = 128,
                        Name = "Ladies' Room",
                        TileX1 = 145,
                        TileY1 = 117,
                        TileX2 = 154,
                        TileY2 = 122,
                        Center = new float[] { 4.5f, 0f, 2.5f },
                        Template = new float[] { 184f, 107.6f, 224f },
                        DoorConnections = new PlayfieldRoomDoorLink[0],
                        Lightmap = new byte[0],
                        CameraAttractors = new PlayfieldRoomAttractor[0],
                    },
                },
            };

            if (rooms.Rooms.Length != 1
                || rooms.Rooms[0].TileX2 != 154
                || rooms.Rooms[0].Name != "Ladies' Room")
            {
                throw new InvalidOperationException("Rooms contract smoke check failed.");
            }
        }

        private static void TestWaterDatFraming()
        {
            List<PlayfieldWaterEntry> entries = new List<PlayfieldWaterEntry>
            {
                new PlayfieldWaterEntry(-1, 0, new float[] { 1f, 2f, 3f }, new short[] { 0 }),
                new PlayfieldWaterEntry(42, 1, new float[] { 4f, 5f, 6f, 7f, 8f, 9f }, new short[] { 0, 1, 2 }),
            };

            int playfieldId;
            List<PlayfieldWaterEntry> parsed = PlayfieldWaterDat.Parse(
                PlayfieldWaterDat.Build(127, entries),
                out playfieldId);
            if (playfieldId != 127
                || parsed.Count != 2
                || parsed[0].RoomIndex != -1
                || parsed[1].RoomIndex != 42
                || parsed[1].Vertices.Length != 6
                || parsed[1].Triangles[2] != 2)
            {
                throw new InvalidOperationException("Water.dat round trip failed.");
            }
        }

        private static void TestPlayfieldDatFileNames()
        {
            if (GameDataPaths.WallsFileName != "Walls.dat"
                || GameDataPaths.DynelsFileName != "Dynels.dat"
                || GameDataPaths.DoorsFileName != "Doors.dat"
                || GameDataPaths.CollisionFileName != "Collision.dat"
                || GameDataPaths.DestinationsFileName != "Destinations.dat"
                || GameDataPaths.WaterFileName != "Water.dat")
            {
                throw new InvalidOperationException(
                    "Playfield dat file names were unexpected.");
            }
        }

        private static void TestItemsDatFileName()
        {
            if (GameDataPaths.ItemsFileName != "items.dat")
            {
                throw new InvalidOperationException(
                    "items.dat file name was unexpected.");
            }
        }

        private static void TestTextExport()
        {
            if (GameDataPaths.TextFileName != "Text.json")
            {
                throw new InvalidOperationException(
                    "Text.json file name was unexpected.");
            }

            string directory = Path.Combine(Path.GetTempPath(), "rdbdataextractor-text-selftest");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, GameDataPaths.TextFileName);
            try
            {
                if (File.Exists(path))
                    File.Delete(path);

                var exporter = new TextExporter("unused", directory);
                var database = new TextDatabase();
                database.Ldb[7] = new Dictionary<int, string>
                {
                    { 1, "from-ldb" },
                    { 2, "ldb-only" },
                    { 3, "a\"b\nc" },
                    { 4, "can't" },
                };
                database.Mdb[7] = new Dictionary<int, string>
                {
                    { 1, "from-mdb" },
                };
                database.Mdb[9] = new Dictionary<int, string>
                {
                    { 0, "other" },
                };

                ExportFileCounts written = exporter.Write(database, false);
                if (written.Written != 1 || written.Skipped != 0)
                {
                    throw new InvalidOperationException(
                        "Text.json write counts were unexpected.");
                }

                ExportFileCounts skipped = exporter.Write(database, false);
                if (skipped.Written != 0 || skipped.Skipped != 1)
                {
                    throw new InvalidOperationException(
                        "Existing Text.json was not skipped.");
                }

                using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(path)))
                {
                    JsonElement entries = document.RootElement;
                    if (entries.GetArrayLength() != 5)
                    {
                        throw new InvalidOperationException(
                            "Text.json entry count was " + entries.GetArrayLength() + ".");
                    }

                    ExpectTextEntry(entries[0], 7, 1, "from-mdb");
                    ExpectTextEntry(entries[1], 7, 2, "ldb-only");
                    ExpectTextEntry(entries[2], 7, 3, "a\"b\nc");
                    ExpectTextEntry(entries[3], 7, 4, "can't");
                    ExpectTextEntry(entries[4], 9, 0, "other");
                }

                string raw = File.ReadAllText(path);
                if (!raw.Contains("can't") || raw.Contains("\\u0027"))
                {
                    throw new InvalidOperationException(
                        "Text.json escaped an apostrophe.");
                }

                bool rejectedEmpty = false;
                try
                {
                    exporter.Write(new TextDatabase(), true);
                }
                catch (InvalidOperationException)
                {
                    rejectedEmpty = true;
                }

                if (!rejectedEmpty)
                {
                    throw new InvalidOperationException(
                        "Empty text database was accepted.");
                }
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        private static void ExpectTextEntry(
            JsonElement entry,
            int category,
            int id,
            string text)
        {
            if (entry.GetProperty("category").GetInt32() != category
                || entry.GetProperty("id").GetInt32() != id
                || entry.GetProperty("text").GetString() != text)
            {
                throw new InvalidOperationException(
                    "Text.json entry "
                    + category
                    + ":"
                    + id
                    + " was unexpected.");
            }
        }

        private static void TestRecoveredItemPrograms()
        {
            // Two repeated effect rows under the same event, and an independent
            // ordered use condition. The typed reader stops at event 24.
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            void Words(params int[] words)
            {
                foreach (int word in words)
                    writer.Write(word);
            }
            Words(51051, 3);
            for (int i = 0; i < 2; i++)
            {
                Words(2, 24, 2 * 1009, 53045, 0, 4, 1, 33, -1, 0);
                Words(1, 0, 2, 9, 91, -10);
            }
            Words(22, 36, 2 * 1009, 3, 4 * 1009, 389, 1, 22, 0, 0, 80, 0, 0, 4);
            byte[] payload = stream.ToArray();
            var programs = ItemProgramReader.Read(payload, 51051, 1);
            if (programs.Events.Count != 1 || programs.Events[24].Count != 2
                || programs.Events[24][1].Criteria[0].Value2 != -1
                || programs.ActionCriteria[3].Count != 3 || programs.ActionCriteria[3][2].Operator != 4)
                throw new InvalidOperationException("Lost event multiplicity or grouped conditions.");

            foreach (byte[] invalid in new[] { payload[..^1], new byte[payload.Length + 1], (byte[])payload.Clone() })
            {
                if (invalid.Length > payload.Length)
                    payload.CopyTo(invalid, 0);
                if (invalid.Length == payload.Length)
                    invalid[16] ^= 1; // malformed 1009 framing
                try
                {
                    ItemProgramReader.Read(invalid, 51051, 1);
                    throw new InvalidOperationException("Accepted malformed item program.");
                }
                catch (InvalidDataException) { }
                catch (EndOfStreamException) { }
            }
        }

        private static void TestItemsDatDynelTypeRoundTrip()
        {
            string path = Path.Combine(Path.GetTempPath(), "rdbdataextractor-items-selftest.dat");
            try
            {
                var templates = new List<ZoneEngine_New.Core.Inventory.Dat.DatItemTemplate>
                {
                    new ZoneEngine_New.Core.Inventory.Dat.DatItemTemplate
                    {
                        ID = 99228,
                        DynelType = 51017,
                        Quality = 1,
                        ItemType = 0,
                    },
                    new ZoneEngine_New.Core.Inventory.Dat.DatItemTemplate
                    {
                        ID = 223372,
                        DynelType = 53051,
                        Quality = 1,
                        ItemType = 0,
                    },
                };

                ItemsDatWriter.Write(path, templates);
                List<ZoneEngine_New.Core.Inventory.Dat.DatItemTemplate> loaded =
                    ZoneEngine_New.Core.Inventory.Dat.ItemsDatReader.Read(path);
                if (loaded.Count != 2
                    || loaded[0].ID != 99228
                    || loaded[0].DynelType != 51017
                    || loaded[1].ID != 223372
                    || loaded[1].DynelType != 53051)
                {
                    throw new InvalidOperationException(
                        "items.dat item/nano DynelType round trip failed.");
                }
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        private static void TestCollisionDatFraming()
        {
            byte[] tilemap = new byte[] { 1, 2, 3, 4 };
            byte[] surface = new byte[] { 9, 8, 7 };
            byte[] framed = PlayfieldCollisionDat.Build(tilemap, surface);
            byte[] parsedTilemap;
            byte[] parsedSurface;
            PlayfieldCollisionDat.Parse(
                framed,
                out parsedTilemap,
                out parsedSurface);

            if (parsedTilemap.Length != tilemap.Length
                || parsedSurface.Length != surface.Length)
            {
                throw new InvalidOperationException(
                    "Collision.dat framing lengths did not round-trip.");
            }

            for (int index = 0; index < tilemap.Length; index++)
            {
                if (parsedTilemap[index] != tilemap[index])
                {
                    throw new InvalidOperationException(
                        "Collision.dat tilemap payload did not round-trip.");
                }
            }

            for (int index = 0; index < surface.Length; index++)
            {
                if (parsedSurface[index] != surface[index])
                {
                    throw new InvalidOperationException(
                        "Collision.dat surface payload did not round-trip.");
                }
            }

            byte[] tilemapOnly = PlayfieldCollisionDat.Build(tilemap, null);
            PlayfieldCollisionDat.Parse(
                tilemapOnly,
                out parsedTilemap,
                out parsedSurface);
            if (parsedTilemap.Length != tilemap.Length || parsedSurface.Length != 0)
            {
                throw new InvalidOperationException(
                    "Collision.dat tilemap-only framing failed.");
            }

            byte[] surfaceOnly = PlayfieldCollisionDat.Build(null, surface);
            PlayfieldCollisionDat.Parse(
                surfaceOnly,
                out parsedTilemap,
                out parsedSurface);
            if (parsedTilemap.Length != 0 || parsedSurface.Length != surface.Length)
            {
                throw new InvalidOperationException(
                    "Collision.dat surface-only framing failed.");
            }
        }
    }
}
