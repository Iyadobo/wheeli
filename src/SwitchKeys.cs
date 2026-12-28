/// Spots a quick tap of Ctrl and left Alt together. Shortcuts that use them with another key do not count,
/// and neither does AltGr, which Windows reports as Ctrl with right Alt.
sealed class SwitchKeys
{
    const uint TapMs = 700;         // both keys have to go down and come up within this long

    bool ctrl, alt, spoiled;
    uint ctrlAt, altAt;

    /// Takes every key press and release. True when one completes the tap.
    public bool Saw(uint vk, bool down, uint time)
    {
        bool isCtrl = vk is 0x11 or 0xA2 or 0xA3, isAlt = vk is 0x12 or 0xA4;
        if (!isCtrl && !isAlt)
        {
            if (down && (ctrl || alt)) spoiled = true;
            return false;
        }
        if (down)
        {
            if (!ctrl && !alt) spoiled = false;
            // Keys repeat while held, so only the first press sets the time.
            if (isCtrl && !ctrl) (ctrl, ctrlAt) = (true, time);
            if (isAlt && !alt) (alt, altAt) = (true, time);
            return false;
        }
        // Windows can hide a release, such as after Ctrl+Alt+Del. The time limit keeps a key that only looks held from counting.
        bool tapped = ctrl && alt && !spoiled && time - ctrlAt <= TapMs && time - altAt <= TapMs;
        if (isCtrl) ctrl = false; else alt = false;
        spoiled |= tapped;          // the second key coming up is the same tap
        return tapped;
    }
}
