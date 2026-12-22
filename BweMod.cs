using HarmonyLib;
using Mafi;
using Mafi.Collections;
using Mafi.Core.Game;
using Mafi.Core.Mods;
using Mafi.Core.Prototypes;

namespace BucketWheelExcavator;

public sealed class BweMod : IMod {
    public bool IsUiOnly => false;
    public ModManifest Manifest { get; }
    public Option<IConfig> ModConfig => default;
    public ModJsonConfig JsonConfig { get; }

    public BweMod(ModManifest manifest) {
        Manifest = manifest;
        JsonConfig = new ModJsonConfig(this);
        BwePatches.Apply(new Harmony("BucketWheelExcavator"));
        Log.Info("BucketWheelExcavator: patches applied");
    }

    public void RegisterPrototypes(ProtoRegistrator registrator) => registrator.RegisterData<BweData>();

    public void RegisterDependencies(DependencyResolverBuilder depBuilder, ProtosDb protosDb, bool gameWasLoaded) { }

    public void EarlyInit(DependencyResolver resolver) { }

    public void Initialize(DependencyResolver resolver, bool gameWasLoaded) =>
        BweTarp.Assets = resolver.TryResolve(out Mafi.Unity.AssetsDb assets) ? assets : null;

    public void MigrateJsonConfig(VersionSlim savedVersion, Dict<string, object> savedValues) { }

    public void Dispose() { }
}
