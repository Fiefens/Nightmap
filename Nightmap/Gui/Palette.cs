using Microsoft.Xna.Framework;

namespace Nightmap
{
    //all the colors. mostly grey, gold = target, blue = anchor
    public static class Palette
    {
        public static readonly Color Bg          = new Color(10, 10, 12);
        public static readonly Color BgDeep      = new Color(5, 5, 7);
        public static readonly Color Panel       = new Color(20, 21, 24);
        public static readonly Color PanelHi     = new Color(30, 31, 36);
        public static readonly Color PanelLo     = new Color(15, 16, 18);
        public static readonly Color Border      = new Color(52, 54, 60);
        public static readonly Color BorderHi    = new Color(112, 114, 122);
        public static readonly Color Text        = new Color(226, 227, 231);
        public static readonly Color TextDim     = new Color(143, 145, 153);
        public static readonly Color TextFaint   = new Color(86, 88, 96);
        public static readonly Color White       = new Color(245, 245, 248);
        public static readonly Color Ink         = new Color(14, 14, 17);   // dark text on light fills

        // sky accents
        public static readonly Color Target      = new Color(255, 206, 112);
        public static readonly Color Anchor      = new Color(124, 192, 255);

        //go / maybe / nope
        public static readonly Color Good        = new Color(128, 204, 156);
        public static readonly Color Warn        = new Color(232, 190, 104);
        public static readonly Color Bad         = new Color(226, 110, 110);

        public static Color ForVerdict(GoVerdict verdict) => verdict switch
        {
            GoVerdict.Go => Good,
            GoVerdict.Caution => Warn,
            _ => Bad
        };

        public static Color Fade(Color c, float a) => c * MathHelper.Clamp(a, 0f, 1f);
    }
}
