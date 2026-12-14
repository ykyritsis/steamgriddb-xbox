using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace LibraryManager.Pads
{
    /// <summary>
    /// What a controller is called and which picture fits it. The numbers are the USB ids that SDL, SDL_GameControllerDB
    /// and Linux' xpad driver list; a brand without an entry here is still recognised by its maker.
    /// </summary>
    internal static class Models
    {
        private static readonly Dictionary<int, string> Names = new Dictionary<int, string>();

        private static readonly Dictionary<int, string> Makers = new Dictionary<int, string>
        {
            { 0x2DC8, "8BitDo" }, { 0x3537, "GameSir" }, { 0x04B4, "Flydigi" }, { 0x37D7, "Flydigi" }, { 0x1532, "Razer" }, { 0x27F8, "Razer" }, { 0x046D, "Logitech" },
            { 0x20D6, "PowerA" }, { 0x24C6, "PowerA" }, { 0x0E6F, "PDP" }, { 0x0F0D, "HORI" }, { 0x146B, "Nacon" }, { 0x3285, "Nacon" }, { 0x10F5, "Turtle Beach" },
            { 0x1038, "SteelSeries" }, { 0x2E24, "Hyperkin" }, { 0x358A, "Backbone" }, { 0x044F, "Thrustmaster" }, { 0x2345, "Machenike" }, { 0x9886, "ASTRO" },
            { 0x3651, "CRKD" }, { 0x0738, "Mad Catz" }, { 0x2C22, "Qanba" }, { 0x0B05, "ASUS" }, { 0x057E, "Nintendo" }, { 0x054C, "PlayStation" }, { 0x28DE, "Steam" },
            { 0x1949, "Amazon" }, { 0x18D1, "Google" }, { 0x0955, "NVIDIA" }, { 0x1B1C, "Corsair" }, { 0x11C1, "EasySMX" }, { 0x2F24, "EasySMX" }
        };

        // A name that already says who made it
        private static readonly Regex Brand = new Regex(@"\b(8BitDo|GameSir|Flydigi|Razer|Logitech|PowerA|PDP|HORI|Nacon|Turtle Beach|SteelSeries|Backbone|GuliKit|EasySMX|BIGBIG ?WON|Machenike|Manba|Mobapad|Hyperkin|CRKD|DualSense|DualShock|Joy-?Con|Xbox|Stadia|Steam)\b", RegexOptions.IgnoreCase);
        private static readonly Regex Maker = new Regex(@"^(Switch|GameCube|ROG)", RegexOptions.IgnoreCase);
        private static readonly Regex Dongle = new Regex(@"receiver|dongle|adapter|for windows|xbox ?360", RegexOptions.IgnoreCase);
        // What these are called when nobody renamed them; the table's names are shorter and say more
        private static readonly Regex Stock = new Regex(@"^((DualSense( Edge)? )?Wireless Controller|Pro Controller|Joy-Con \([LR]\))$", RegexOptions.IgnoreCase);

        static Models()
        {
            Add(0x045E, "Xbox 360 Controller", 0x028E, 0x028F, 0x0291, 0x02A1, 0x0719);
            Add(0x045E, "Xbox Elite Controller", 0x02E3, 0x0B00, 0x0B02, 0x0B05, 0x0B22);
            Add(0x045E, "Xbox Adaptive Controller", 0x0B0A, 0x0B0C, 0x0B21);
            Add(0x054C, "DualShock 4", 0x05C4, 0x09CC, 0x0BA0);
            Add(0x054C, "DualSense", 0x0CE6);
            Add(0x054C, "DualSense Edge", 0x0DF2);
            Add(0x054C, "DualShock 3", 0x0268);
            Add(0x057E, "Switch Pro Controller", 0x2009);
            Add(0x057E, "Switch 2 Pro Controller", 0x2069);
            Add(0x057E, "Joy-Con", 0x2006, 0x2007, 0x200E, 0x2066, 0x2067, 0x2068);
            Add(0x057E, "GameCube Controller", 0x0337, 0x2073);

            Add(0x2DC8, "8BitDo Ultimate", 0x2002, 0x3011, 0x3012, 0x3013, 0x3106, 0x3109, 0x6007, 0x200F, 0x201B);
            Add(0x2DC8, "8BitDo Ultimate C", 0x2003, 0x2025, 0x3015, 0x3016, 0x3017);
            Add(0x2DC8, "8BitDo Ultimate 2C", 0x301B, 0x301C, 0x301D, 0x310A);
            Add(0x2DC8, "8BitDo Ultimate 2", 0x310B, 0x6011, 0x6012);
            Add(0x2DC8, "8BitDo Ultimate 3", 0x202F, 0x901B);
            Add(0x2DC8, "8BitDo Ultimate Mini", 0x2019);
            Add(0x2DC8, "8BitDo Pro 2", 0x2000, 0x201E, 0x3010, 0x6003, 0x6006, 0x6103);
            Add(0x2DC8, "8BitDo Pro 3", 0x6009);
            Add(0x2DC8, "8BitDo SN30 Pro", 0x2100, 0x2101, 0x6001, 0x6101, 0x9012);
            Add(0x2DC8, "8BitDo SN30 Pro+", 0x6002, 0x6102);
            Add(0x2DC8, "8BitDo SF30 Pro", 0x6000, 0x6100);
            Add(0x2DC8, "8BitDo N30 Pro 2", 0x2865, 0x9015);
            Add(0x2DC8, "8BitDo N30 Pro", 0x3810, 0x3820, 0x9000, 0x9001);
            Add(0x2DC8, "8BitDo M30", 0x0651, 0x200A, 0x5001, 0x5006, 0x5101);
            Add(0x2DC8, "8BitDo SN30", 0x2840, 0x2862, 0x3000, 0x5103, 0xAB20);
            Add(0x2DC8, "8BitDo SF30", 0x2830, 0x3001, 0xAB21);
            Add(0x2DC8, "8BitDo N30", 0x02E0, 0x1003, 0x1080, 0x2820, 0x5104, 0xAB12);
            Add(0x2DC8, "8BitDo P30", 0x5107, 0x5108);
            Add(0x2DC8, "8BitDo Lite SE", 0x5111);
            Add(0x2DC8, "8BitDo Lite 2", 0x5112);
            Add(0x2DC8, "8BitDo 64", 0x2869, 0x3019, 0x3830, 0x9002);
            Add(0x2DC8, "8BitDo Zero 2", 0x3230, 0x9018);
            Add(0x2DC8, "8BitDo Micro", 0x9020);
            Add(0x2DC8, "8BitDo NEOGEO", 0x9025);

            Add(0x3537, "GameSir T4 Kaleid", 0x1004);
            Add(0x3537, "GameSir Cyclone 2", 0x100B);
            Add(0x3537, "GameSir Nova 2 Lite", 0x100F);
            Add(0x3537, "GameSir G7 SE", 0x1010);
            Add(0x3537, "GameSir G7 Pro", 0x1022, 0x109C, 0x10B8);
            Add(0x3537, "GameSir Tarantula Pro", 0x103C);
            Add(0x3537, "GameSir Super Nova", 0x103E);
            Add(0x3537, "GameSir Nova Lite", 0x1040);
            Add(0x3537, "GameSir Tegenaria Lite", 0x1094);
            Add(0x3537, "GameSir Kaleid Flux", 0x1097);
            Add(0x3537, "GameSir X5 Lite", 0x1116);
            Add(0x05AC, "GameSir G4", 0x022D, 0x044D);
            Add(0x05AC, "GameSir G3", 0x033D, 0x055B);
            Add(0x05AC, "GameSir G5", 0x057A);
            Add(0x05AC, "GameSir T3", 0x061A);
            Add(0x20BC, "GameSir T4w", 0x5656);

            Add(0x04B4, "Flydigi Apex", 0x2410);
            Add(0x04B4, "Flydigi Vader", 0x2411, 0x2412);
            Add(0x37D7, "Flydigi Vader", 0x2401, 0x2816);
            Add(0x37D7, "Flydigi Apex 5", 0x2501);
            Add(0x37D7, "Flydigi Apex 6", 0x2502);
            Add(0x37D7, "Flydigi Direwolf 4", 0x2414);
            Add(0x1532, "Razer Wolverine V2", 0x0A29);
            Add(0x1532, "Razer Wolverine V3 Pro", 0x0A57, 0x0A59);
            Add(0x27F8, "Razer Kishi", 0x0BBF);
            Add(0x046D, "Logitech F310", 0xC21D, 0xC216);
            Add(0x046D, "Logitech F510", 0xC21E, 0xC218);
            Add(0x046D, "Logitech F710", 0xC21F, 0xC219);
            Add(0x0B05, "ROG Raikiri", 0x1A38);
            Add(0x0B05, "ROG Raikiri Pro", 0x1ABB);
            Add(0x0B05, "ROG Raikiri II", 0x1C91, 0x1C92, 0x1C96, 0x1D04);
            Add(0x3285, "Nacon Revolution 5 Pro", 0x0662, 0x0D16, 0x0D17, 0x0D18, 0x0D19);
            Add(0x3285, "Nacon MG-X Pro", 0x0305);
            Add(0x10F5, "Turtle Beach Recon", 0x7005, 0x7008);
            Add(0x10F5, "Turtle Beach Stealth Ultra", 0x7073);
            Add(0x2345, "Machenike G5 Pro", 0xE00B);
            Add(0x28DE, "Steam Controller", 0x1102, 0x1142);
        }

        private static void Add(int vendor, string name, params int[] products)
        {
            foreach (var p in products) Names[vendor << 16 | p] = name;
        }

        /// <summary>A controller sold on its own, as opposed to the controls of a handheld by the same maker.</summary>
        internal static bool Knows(int vendor, int product) { return Names.ContainsKey(vendor << 16 | product); }

        /// <summary>The name is one of a maker other than Microsoft.</summary>
        internal static bool SaysOther(string reported)
        {
            var brand = Brand.Match(reported ?? "");
            return brand.Success && !brand.Value.StartsWith("Xbox", StringComparison.OrdinalIgnoreCase);
        }

        /// <param name="reported">What the controller, or Windows' Bluetooth page, calls it.</param>
        internal static string Name(int vendor, int product, string reported, bool bluetooth)
        {
            reported = (reported ?? "").Trim();
            if (Stock.IsMatch(reported) && Names.ContainsKey(vendor << 16 | product)) reported = "";
            // Many brands can say they are an Xbox controller; their own name still tells. Over Bluetooth it is also the
            // name the player may have given it.
            if (bluetooth && reported.Length > 0 || Brand.IsMatch(reported) && !Dongle.IsMatch(reported) && vendor != 0x045E) return reported;
            var other = Brand.Match(reported);
            if (vendor == 0x045E && other.Success && !Dongle.IsMatch(reported) && !other.Value.StartsWith("Xbox", StringComparison.OrdinalIgnoreCase)) return reported;
            if (vendor == 0x045E && other.Success && Regex.IsMatch(reported, "receiver|dongle|adapter", RegexOptions.IgnoreCase) && !other.Value.StartsWith("Xbox", StringComparison.OrdinalIgnoreCase)) return other.Value + " controller";
            string name;
            if (Names.TryGetValue(vendor << 16 | product, out name)) return name;
            if (vendor == 0x045E) return "Xbox Wireless Controller";
            if (Makers.TryGetValue(vendor, out name)) return name + " controller";
            return reported.Length > 0 && !Dongle.IsMatch(reported) ? reported : "Controller";
        }

        /// <summary>The photo, one of the widget's Assets\Pads. Empty when there is none of this controller: a photo of another one would be wrong.</summary>
        internal static string Picture(string name, int vendor, int product)
        {
            Func<string, bool> says = words => Regex.IsMatch(name, words, RegexOptions.IgnoreCase);
            string known;
            // A controller the player renamed is looked up by its number
            if (!Brand.IsMatch(name) && !Maker.IsMatch(name) && Names.TryGetValue(vendor << 16 | product, out known)) name = known;

            if (says(@"8BitDo"))
            {
                return says(@"Ultimate 2C") ? "8bitdo-ultimate-2c" : says(@"Ultimate C") ? "8bitdo-ultimate-c"
                    : says(@"\bPro 2\b") && !says(@"N30") ? "8bitdo-pro-2" : says(@"Lite SE") ? "8bitdo-lite-se" : says(@"Micro") ? "8bitdo-micro" : "";
            }
            if (says(@"GameSir")) return says(@"\bX5\b") ? "gamesir-x5-lite" : "";
            if (says(@"Backbone")) return "backbone";
            if (says(@"\bF310\b")) return "logitech-f310";
            if (says(@"\bF510\b")) return "logitech-f510";
            if (says(@"\bF710\b")) return "logitech-f710";
            if (says(@"GameCube")) return "gamecube";
            if (says(@"DualSense Edge")) return "dualsense-edge";
            if (says(@"DualSense")) return "dualsense";
            if (says(@"DualShock 4")) return "dualshock-4";
            if (says(@"Switch 2 Pro")) return "switch-2-pro";
            if (says(@"Switch Pro")) return "switch-pro";
            if (says(@"Joy-?Con")) return "joy-con";
            if (says(@"Steam Controller") && product != 0x1302 && product != 0x1303 && product != 0x1304) return "steam-controller";
            if (says(@"Elite")) return "xbox-elite";
            if (says(@"Adaptive")) return "xbox-adaptive";
            if (says(@"Xbox 360")) return "xbox-360";
            // The generation before the Series one: no Share button, another D-pad
            if (vendor == 0x045E && (product == 0x02D1 || product == 0x02DD || product == 0x02E0 || product == 0x02EA || product == 0x02FD || product == 0x0B20)) return "xbox-one";
            return vendor == 0x045E && product != 0x0202 && product != 0x0285 && product != 0x0289 ? "xbox" : "";
        }

        /// <summary>The photo of a handheld, by the model Windows reports.</summary>
        internal static string Handheld(string model)
        {
            Func<string, bool> says = words => Regex.IsMatch(model, words, RegexOptions.IgnoreCase);
            return says(@"RC73X") ? "xbox-ally-x" : says(@"RC73Y") ? "xbox-ally" : says(@"RC71L") ? "rog-ally" : says(@"Jupiter|Galileo|Steam Deck") ? "steam-deck" : says(@"83E1|Legion Go 8") ? "legion-go" : "";
        }
    }
}
