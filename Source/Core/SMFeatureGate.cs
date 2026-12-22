using System;
using Verse;
using RimWorld;

namespace StorageMechanism
{
    public static class SMFeatureGate
    {
        private static bool Safe(Func<bool> probe)
        {
            try { return probe(); }
            catch (Exception) { return false; }
        }
        public static bool Odyssey => Safe(() => ModsConfig.OdysseyActive);
        public static bool Biotech => Safe(() => ModsConfig.BiotechActive);
        public static bool Royalty => Safe(() => ModsConfig.RoyaltyActive);
        public static bool Ideology => Safe(() => ModsConfig.IdeologyActive);
        public static bool Anomaly => Safe(() => ModsConfig.AnomalyActive);
        public static bool Active(string id) => Safe(() =>
            ModLister.GetActiveModWithIdentifier(id, true) != null || ModsConfig.IsActive(id));
        public static bool AnyActiveContaining(string token) => Safe(() =>
        {
            if (string.IsNullOrEmpty(token)) return false;
            var mods = ModsConfig.ActiveModsInLoadOrder;
            if (mods == null) return false;
            foreach (ModMetaData m in mods)
            {
                string pid = m?.PackageIdNonUnique ?? m?.PackageId;
                if (!string.IsNullOrEmpty(pid) &&
                    pid.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        });
        public static bool Dms => Active("aoba.deadmanswitch.core");
        public static bool Exosuit => Active("aoba.exosuit.framework");
        public static bool MechBay => Biotech || Dms || Exosuit;
        public static bool Fortified => Dms && Active("aoba.framework");
        public static bool MechStorage => Active("whitegiver.dms.mechstorage");
        public static bool CeleTech => Active("tot.celetech.mkiii") || Active("celetech.mkiii");
        public static bool Vehicles => Active("smashphil.vehicleframework");
        public static bool Factories => Active("oskarpotocki.vanillafactionsexpanded.core");
        public static bool PickUpAndHaul => Active("memegoddess.pickupandhaul") || Active("mehni.pickupandhaul");
        public static bool VoidVault => Active("local.voidvault") || AnyActiveContaining("voidvault");
        public static bool AmmoPipeline => Active("reel.turretpipeline") || Factories;
        public static bool AllowsTransporter(CompTransporter transporter)
        {
            return transporter != null && (Royalty || Odyssey || transporter.Shuttle == null);
        }
        public static Type OptionalType(bool active, string name)
        {
            if (!active) return null;
            try { return GenTypes.GetTypeInAnyAssembly(name); }
            catch (Exception) { return null; }
        }
    }
}
