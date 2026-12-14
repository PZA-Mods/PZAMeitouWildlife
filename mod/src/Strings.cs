// PZA's Wildlife for Meitou. Author: PZA. Licence: GPLv3 or later.
// Every user-visible string: English compiled in, Russian / Chinese / Japanese from lang\meitou.<code>.txt (PZA's Meitou UI's PzaStrings: "key =
// text", {1}..{9} placeholders checked against English). Log lines stay English (they are for us). The Settings page's labels are attribute
// constants and show in English for now, as in PZA's other Meitou mods.
namespace PZA.Wildlife.Meitou;

public static class Strings
{
    public static class En
    {
        public const string CarrionLabel = "Birds at carrion";
        public const string CarrionHint = "Birds come down to corpses, land beside them and peck, and burst up when someone comes within about 20 m. Birds also beat their wings as they fly, land and take off. One ready-made look, nothing to tune.";
        public const string AnimatedLabel = "Animated birds";
        public const string AnimatedHint = "The game's own birds really beat their wings, glide, land, fold their wings, hop and take off, on Mesh2Motion's bird skeleton and animations (CC0). Off: simpler bent wing poses. Only drawn, never saved.";
        public const string BloodLabel = "Blood while pecking";
        public const string BloodHint = "A small spray of blood where a bird bites at the body. Only drawn, never saved. Needs Meitou 0.22.2-nightly.20261123 or newer.";
        public const string FirefliesLabel = "Swamp fireflies";
        public const string FirefliesHint = "Warm glowing fireflies drift over the Swamp from dusk until dawn. Visual only, never saved.";
        public const string NightSoundsLabel = "Night sounds";
        public const string NightSoundsHint = "The night ambience (the swamp's frogs and insects, the canyons' crickets) starts at dusk instead of 23:00, and its calls are a little louder. Sound only, never saved.";
        public const string FroxLabel = "Froxlotls";
        public const string FroxHint = "Froxlotls rest at the Swamp's water edges in a few bright colours, more at night, crawl about now and then, and dash into the water and swim away under the surface when anyone comes within about 7 m. Model and colours by TheIvoryDisaster. Only drawn, never saved.";
        public const string FrogsLabel = "Swamp frogs";
        public const string FrogsHint = "Frogs sit at the Swamp's water edges, more at night, and leap into the water with a splash when anyone comes within about 7 m. Only drawn, never saved.";
        public const string StiltsLabel = "Mire stilts";
        public const string StiltsHint = "Tall wading birds with leathery wings fly into the Swamp, land in the shallows, wade and hunt: a slow stalk, a fast strike, and now and then a frog or a froxlotl swallowed. More at dusk and dawn; they take off when anyone comes within about 15 m. Only drawn, never saved.";
        public const string BonesLabel = "Skeletons";
        public const string BonesHint = "A corpse still lying in the loaded world turns to bare bones some game hours after death: the game's own bone props laid in the body's pose. Humans and Shek only (Hive, Skeletons, Fishmen and animals keep their bodies). Worn gear stays drawn on the bones, hanging in the body's pose, and stays in the corpse's inventory, so it can still be looted. Only drawn, never saved: switch it off and the bodies show as before. Off by default.";
        public const string BonesHoursLabel = "Hours until bones";
        public const string BonesHoursHint = "Game hours from death until a corpse shows as bones, 1 to 11 (default 8; flies come at 4). The game itself takes a corpse lying in the open away 12 game hours after death, and at once when its area unloads, so bones cannot wait for days. A body carried or kept in a bed or cage keeps its clock at 6 hours at most, as in the game. In a joined multiplayer game the hours count from when you first saw the body dead.";
        public const string RemainsLabel = "Bones stay (game hours)";
        public const string RemainsHint = "The game takes a body away 12 game hours after death. The bones stay where the body lay for this many more game hours (0 to 12, default 12, so a body is flesh for 12 hours and bones for 12 more). Only a drawing: nothing to loot, not saved, and gone when you load a save or the area unloads. 0 = the bones go with the body.";
        public const string LangLabel = "Language";
        public const string LangHint = "auto = the game's language. Needs a restart of the game.";
    }

    public static readonly (string Key, string En)[] Table =
    [
        ("mod.name", "PZA's Wildlife"),
        ("set.carrion", En.CarrionLabel),
        ("set.carrion.hint", En.CarrionHint),
        ("set.animated", En.AnimatedLabel),
        ("set.animated.hint", En.AnimatedHint),
        ("set.blood", En.BloodLabel),
        ("set.blood.hint", En.BloodHint),
        ("set.fireflies", En.FirefliesLabel),
        ("set.fireflies.hint", En.FirefliesHint),
        ("set.night", En.NightSoundsLabel),
        ("set.night.hint", En.NightSoundsHint),
        ("set.frogs", En.FrogsLabel),
        ("set.frogs.hint", En.FrogsHint),
        ("set.frox", En.FroxLabel),
        ("set.frox.hint", En.FroxHint),
        ("set.stilts", En.StiltsLabel),
        ("set.stilts.hint", En.StiltsHint),
        ("set.bones", En.BonesLabel),
        ("set.bones.hint", En.BonesHint),
        ("set.bones.hours", En.BonesHoursLabel),
        ("set.bones.hours.hint", En.BonesHoursHint),
        ("set.bones.remains", En.RemainsLabel),
        ("set.bones.remains.hint", En.RemainsHint),
        ("set.lang", En.LangLabel),
        ("set.lang.hint", En.LangHint),
        ("debug.toggle", "Wildlife: birds at carrion on / off"),
        ("cmd.about", "Wildlife: what the mod is doing on your screen (help, status)"),
        ("cmd.help", "wildlife help: this list. wildlife status: what the mod is doing on your screen. Anyone may run both. There are no admin commands: Wildlife only draws, so each player sets their own switches in Settings > Mods."),
        ("cmd.status", "PZA's Wildlife {0}: {1}."),
        ("cmd.own", "your own game"),
        ("cmd.joined", "a joined game, drawn from what you see"),
        ("cmd.on", "on"),
        ("cmd.off", "off"),
        ("cmd.status.birds", "Birds at carrion {0}: {1} birds held, {2} corpses tracked."),
        ("cmd.status.bones", "Skeletons {0}: {1} corpses turned to bones since the start, {2} remains drawn."),
        ("cmd.status.swamp", "Swamp near you: {0} fireflies, {1} frogs, {2} froxlotls, {3} mire stilts."),
    ];

    public static readonly PZA.MeitouUi.PzaStrings Text = new(Table);
    public static string T(string key) => Text.T(key);
}
