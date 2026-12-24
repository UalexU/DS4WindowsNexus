namespace Nexus.Viiper;

public readonly record struct StandardFeedback(byte Large, byte Small, bool MotorsUpdated,
    bool ColorUpdated, bool BlinkUpdated, byte Red, byte Green, byte Blue, byte FlashOn, byte FlashOff)
{
    public static StandardFeedback Decode(string name, byte[] packet)
    {
        if (packet.Length != GamepadContract.Get(name).FeedbackBytes) throw new InvalidDataException("Wrong upstream feedback packet size.");
        return name switch
        {
            "xbox360" => new(packet[0], packet[1], true, false, false, 0, 0, 0, 0, 0),
            "dualshock4" => new(packet[2], packet[1], (packet[0] & 1) != 0, (packet[0] & 2) != 0,
                (packet[0] & 4) != 0, packet[3], packet[4], packet[5], packet[6], packet[7]),
            // VIIPER v0.10.0+: updateFlags1-3, rumbleSmall, rumbleLarge, RGB, playerLeds, then R2/L2 trigger effects.
            // Rumble applies for Rumble (0x01) or HapticsSelect (0x02) in flags1; the lightbar for 0x04 in flags2.
            _ => new(packet[4], packet[3], (packet[0] & 3) != 0, (packet[1] & 4) != 0, false, packet[5], packet[6], packet[7], 0, 0)
        };
    }
}
