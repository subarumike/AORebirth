namespace LoginEngine.CharacterCreation
{
    using AORebirth.Core.GameData;
    using AORebirth.Database.Domain.CharacterCreation;
    using AORebirth.Interfaces.Persistence.CharacterCreation;

    /// <summary>Resolves the profession kit before opening the character creation transaction.</summary>
    internal static class CharacterStartPackageApplier
    {
        static readonly object Gate = new object();
        static ICharacterStartPackageDao _packages;

        public static CharacterStartProfessionPackage RequirePackage(int professionId)
        {
            // A profession StartPackages.json leaves out starts with nothing.
            return ResolvePackages().TryGetPackage(professionId)
                ?? new CharacterStartProfessionPackage(professionId, string.Empty, string.Empty, null, null);
        }

        static ICharacterStartPackageDao ResolvePackages()
        {
            lock (Gate)
            {
                if (_packages != null)
                    return _packages;

                string root = GameDataPaths.ResolveRuntimeRoot();
                _packages = new JsonCharacterStartPackageDao(root);
                return _packages;
            }
        }
    }
}
