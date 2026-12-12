using System;

namespace DefectLax
{
    public enum Slot { None, Head, Core, Ribbon, Shell, Broken, Glass, Frost, Lightning, Plasma, Spurt, ElectricRing, PlasmaRing, Dark }

    // Match on object ancestry as well as names. A number of the scene effects
    // also exist in the Blue Angel fight and on non-hostile vegetation.
    public static class Targets
    {
        public const string Arena = "Bay_Island_Basement_boss";
        public static bool InArena(string scene) { return String.Equals(Arena, scene, StringComparison.OrdinalIgnoreCase); }
        public static bool Boulder(string name)
        {
            return name=="Bone_Boulder BlueWhale" || name=="Bone_Boulder BlueWhale(Clone)" || name=="Bone_Boulder BlueWhale (Clone)";
        }
        public static bool Glass(string n)
        {
            if (n.EndsWith("(Clone)", StringComparison.Ordinal)) n = n.Substring(0,n.Length-7).TrimEnd();
            return n == "BlueWhale Heatseeker New" || n == "BlueWhale Heatseeker New White Variant" || n == "BlueWhale Heatseeker";
        }

        public static Slot Classify(string path)
        {
            string n = path.Substring(path.LastIndexOf('/')+1);
            if (Glass(n)) return Slot.Glass;
            int b = path.IndexOf("/Blue Whale Boss/", StringComparison.Ordinal);
            if (b >= 0) {
                string rel = path.Substring(b+"/Blue Whale Boss/".Length);
                if (rel == "Sorting Group/Head") return Slot.Head;
                if (rel == "Sorting Group/shell/flat_barrel_curve_top") return Slot.Shell;
                if (rel == "Sorting Group/shell _broken/flat_barrel_curve_top" ||
                    rel == "blue_whale_sink_corpse/shell/art/flat_barrel_curve_top") return Slot.Broken;
                if (n=="blob_sprite" && rel.Contains("/Blue Whale Inner Blob")) return Slot.Core;
                if (rel.StartsWith("Sorting Group/tendrils/Blue Whale Tendril", StringComparison.Ordinal) &&
                    n.StartsWith("Blue Whale Tendril", StringComparison.Ordinal)) return Slot.Ribbon;
                if (rel=="Blue_Whale_white_cast/explosions" || rel=="Pt Charge Explosions") return Slot.Lightning;
                if (rel=="Blue_Whale_white_cast/explosions/burst" || rel=="Pt Charge Explosions/burst") return Slot.ElectricRing;
                if (rel=="Pt Damaging Orbs/particle_barrel_splash (3)" || rel=="Pt Damaging Orbs/particle_barrel_splash (4)") return Slot.Spurt;
            }
            if (path.Contains("/Vine Sets/") && path.Contains("/Pustules/Lifeblood Vine Pustule Large")) {
                if (n=="lifeblood_pustule_large") return Slot.Frost;
                if (path.Contains("/Pt Projectiles/blue_vine_burst_particle_projectiles")) {
                    if (n.StartsWith("blue_vine_burst_particle_projectiles",StringComparison.Ordinal)) return Slot.Plasma;
                    if (n=="burst (1)") return Slot.PlasmaRing;
                }
            }
            return Slot.None;
        }
    }
}
