namespace SickPointer;

// Physical pairs retain their original slot numbers (A = 0/1, B = 2/3).
// Numbered pointers use stable negative keys, starting at -2.
internal static class Seat
{
    internal const int FirstLocal = -2;

    internal static string Name(int seat)
    {
        if (seat == -1) throw new ArgumentOutOfRangeException(nameof(seat));
        if (seat <= FirstLocal) return (-(long)seat - 1).ToString();
        string label = "";
        do
        {
            label = (char)('A' + seat % 26) + label;
            seat = seat / 26 - 1;
        } while (seat >= 0);
        return label;
    }
    internal static string Title(int seat) => seat switch
    {
        <= FirstLocal => T("LocalSeat", Name(seat)),
        _ => T("PhysicalSeat", Name(seat))
    };
}
