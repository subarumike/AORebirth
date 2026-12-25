namespace ZoneEngine_New.Core.GameData
{
    using System;

    /// <summary>One concrete item family from GameData/ItemTemplates.json.</summary>
    public sealed class HashInstance
    {
        internal const int FullAcceptanceBasisPoints = 10_000;

        public HashInstance(string hash, int[] templateIds)
        {
            ArgumentException.ThrowIfNullOrEmpty(hash);
            ArgumentNullException.ThrowIfNull(templateIds);
            if (templateIds.Length == 0)
                throw new ArgumentException("At least one TemplateId is required.", nameof(templateIds));

            Hash = hash;
            TemplateIds = templateIds;
        }

        public string Hash { get; }

        public int[] TemplateIds { get; }

        internal int CorpseAcceptanceBasisPoints { get; init; } = FullAcceptanceBasisPoints;

        internal bool UseTemplateQualityForCorpse { get; init; }

        internal bool RollCorpseQualityWithinRange { get; init; }
    }
}
