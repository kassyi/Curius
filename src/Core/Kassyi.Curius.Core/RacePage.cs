namespace Kassyi.Curius.Core;

/// <summary>The records of 1024 elements of a range, and the site of the last write and read of each.</summary>
internal sealed class RacePage
{
    /// <summary>The number of elements of a page.</summary>
    public const int Elements = 1024;

    /// <summary>The bytes one page takes: a record and two sites per element.</summary>
    public const int Bytes = Elements * (16 + 4 + 4);

#pragma warning disable SA1401 // Read or written while an access is checked: fields for speed
    /// <summary>The records.</summary>
    public readonly RaceEntry[] Entries = new RaceEntry[Elements];

    /// <summary>The site of the last write of each element.</summary>
    public readonly int[] WriteSite = new int[Elements];

    /// <summary>The site of the one read of each element.</summary>
    public readonly int[] ReadSite = new int[Elements];
#pragma warning restore SA1401

    /// <summary>Makes every element empty.</summary>
    public void Clear()
    {
        Array.Clear(Entries);
        Array.Clear(WriteSite);
        Array.Clear(ReadSite);
    }
}
