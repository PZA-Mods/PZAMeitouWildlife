// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// The code mod's entry (meitou.json "entry"). Patches are applied inside Initialize (MeitouClient docs/modding.md "Harmony"). Anything missing ->
// the mod stays off with a line saying why; the game goes on with its own birds.
using System.Reflection;
using Meitou.Localisation;
using Meitou.Modding;

namespace PZA.Wildlife.Meitou;

public sealed class WildlifeMod : IMod, IModDataPhase
{
    readonly PZA.Campfire.Meitou.CampfireMod _campfire = new();

    public void EditData(ModDataContext context) => _campfire.EditData(context);

    public void EditLateData(ModDataContext context)
    {
        try { _campfire.EditLateData(context); }
        catch (Exception e) { Log.Line("campfire data phase skipped (" + e.GetType().Name + ": " + e.Message + ")"); }
    }

    public void Initialize(ModContext context)
    {
        Log.Sink = context.Log;
        FroxMesh.Folder = context.Folder;
        BirdRig.Folder = context.Folder;
        StiltMesh.Folder = context.Folder;
        BonesLook.Folder = context.Folder;
        var group = context.AddSettings(Driver.Settings);   // single AddSettings for Wildlife + Weathered + Skies + Campfire
        if (typeof(ModSettingsGroup).GetMethod("MakeServerWide", [typeof(string[])]) is { } serverWide)
        {
            try
            {
                serverWide.Invoke(group, [new[]
                {
                    nameof(WildSettings.CampfireEnabled),
                    nameof(WildSettings.CampfireWarmthRecovery),
                    nameof(WildSettings.CampfireIncludeFriendlyNpcs),
                }]);
            }
            catch (Exception e) { Log.Line("campfire: settings stay each player's own (" + e.GetBaseException().Message + ")"); }
        }

        string version = typeof(WildlifeMod).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        int plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        Log.Line($"{version} for Meitou, by PZA: birds at carrion {(Driver.Settings.Carrion ? "ON" : "off")} (preset Carrion: pull "
                 + $"{Preset.FreshPull / 10:0} m fresh / {Preset.OldPull / 10:0} m old, up to {Preset.FreshCap} birds a corpse, flee within {Preset.FleeRadius / 10:0} m); "
                 + $"swamp fireflies {(Driver.Settings.Fireflies ? "ON" : "off")}");
        foreach (var line in Strings.Text.Init(context.Folder, Loc.Language?.Code ?? "en", Driver.Settings.Language, "lang/meitou.{code}.txt"))
            Log.Line(line);

        // the worn gear first: it stands on its own, so it stays when the birds must stay off (and the birds stay when it fails)
        try { StartWeathered(context); }
        catch (Exception e) { Log.Line("weathered gear stays OFF (" + e.GetType().Name + ": " + e.Message + ")"); }

        // Skies & Weather (atmosphere, lightning, thunder; StormSea stays in Natural Disasters)
        try { StartSkies(context); }
        catch (Exception e) { Log.Line("skies stays OFF (" + e.GetType().Name + ": " + e.Message + ")"); }

        // Campfire & Rest Rituals (fixed SlowWorld + RenderKey + rain scale)
        try { StartCampfire(context); }
        catch (Exception e) { Log.Line("campfire stays OFF (" + e.GetType().Name + ": " + e.Message + ")"); }

        if (!Start(context.Harmony)) return;
        context.AddFrame(Access.OnFrame);
        DecayLook.Context = context;
        context.AddFrame(DecayLook.OnFrame);
        Log.Line(BiteEffects.Setup(context));
        Log.Line(SwampSounds.Setup(context));
        Log.Line(ConsoleCommands.Register(context, version));
        context.AddDebugCommand(Strings.T("debug.toggle"), _ =>
        {
            Driver.Settings.Carrion = !Driver.Settings.Carrion;
            return Driver.Settings.Carrion ? "ON" : "off";
        });
    }

    /// <summary>In a method of its own: a game member it lacks then fails here, not in Initialize.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void StartWeathered(ModContext context) => new PZA.Weathered.Meitou.WeatheredMod().Initialize(context);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void StartSkies(ModContext context) => PZA.Skies.Meitou.SkiesMod.Begin(context, PZA.Skies.Meitou.Driver.Settings);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void StartCampfire(ModContext context) => _campfire.Begin(context);

    /// <summary>Resolves the game's members and patches; false (with a line) when anything is missing. Public for the offline check.</summary>
    public static bool Start(HarmonyLib.Harmony harmony)
    {
        var missing = Access.ResolveAll();
        if (missing.Count > 0)
        {
            Log.Line("stays OFF: the game lacks " + string.Join("; ", missing) + " (built for Meitou 0.20.1)");
            return false;
        }
        try
        {
            foreach (var line in Patches.Apply(harmony)) Log.Line(line);
            Log.Line(Access.JoinedLine);
            return true;
        }
        catch (Exception e)
        {
            Log.Line("stays OFF: patching failed (" + e.GetType().Name + ": " + e.Message + ")");
            return false;
        }
    }
}
