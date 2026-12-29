// The profiles signed in on the console: their names, ids and pictures.
//
//     foreach (ConsoleProfile profile in ConsoleProfile.SignedIn)
//         greeting.Text = $"Hello, {profile.Gamertag}";
//     Guide.SigninChanged += _ => Refresh();
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Adk360.Platform;

/// <summary>
/// A profile signed in on the console, as it was when read: its name, its ids and its picture. An app greets its user by
/// it, or keeps each user's settings under <see cref="OfflineXuid"/>.
/// </summary>
/// <example>
/// <code>
/// ConsoleProfile profile = ConsoleProfile.Get(XboxApp.GamePads.LastUserIndex) ?? ConsoleProfile.SignedIn.FirstOrDefault();
/// title.Text = profile == null ? "Nobody is signed in" : profile.Gamertag;
/// Guide.SigninChanged += _ => Refresh();
/// </code>
/// </example>
/// <remarks>
/// Read anew each time: <see cref="Guide.SigninChanged"/> says when to read again, and
/// <see cref="Guide.ShowSigninAsync"/> lets the user sign in. Off the console nobody is signed in.
/// </remarks>
public sealed unsafe class ConsoleProfile
{
    const string Xam = "xam.xex";
    // xam.xex's exports, by ordinal (xsdk:imports/imports.txt).
    [DllImport(Xam, EntryPoint = "#528")] static extern uint XamUserGetSigninState(uint userIndex);
    [DllImport(Xam, EntryPoint = "#551")] static extern uint XamUserGetSigninInfo(uint userIndex, uint flags, byte* info);
    [DllImport(Xam, EntryPoint = "#751")]
    static extern uint XamReadTile(uint tileType, uint titleId, ulong itemId, uint userIndex, byte* buffer, uint* bufferSize, void* overlapped);

    // XamUserGetSigninInfo's answer, 0x28 bytes: the id at 0, the sign-in state at 0x0C, the name, 16 bytes, at 0x18.
    const int SigninInfoBytes = 0x28, NameAt = 0x18, NameBytes = 16;
    // Its flag for the id the profile has on the console itself, whether or not it's signed in to Xbox LIVE.
    const uint OfflineXuidOnly = 2;
    const uint GamerPictureTile = 2;
    // The most a picture's file is taken to be.
    const int MaxPictureBytes = 1 << 20;

    ConsoleProfile()
    {
    }

    /// <summary>
    /// The most profiles signed in at once: one for each controller.
    /// </summary>
    public const int MaxUsers = 4;

    /// <summary>
    /// The user (0-3): the controller the profile is signed in on.
    /// </summary>
    public int UserIndex { get; private set; }

    /// <summary>
    /// The profile's name, up to 15 characters.
    /// </summary>
    public string Gamertag { get; private set; }

    /// <summary>
    /// The profile's id: the one Xbox LIVE knows it by while it's signed in there, else <see cref="OfflineXuid"/>.
    /// </summary>
    public ulong Xuid { get; private set; }

    /// <summary>
    /// The id the profile has on this console, the same whether or not it's signed in to Xbox LIVE: what to keep a
    /// user's own data under.
    /// </summary>
    public ulong OfflineXuid { get; private set; }

    /// <summary>
    /// Whether the profile is signed in to Xbox LIVE, not only on the console.
    /// </summary>
    public bool IsOnline { get; private set; }

    /// <summary>
    /// The profiles signed in now, by controller; empty when nobody is, and off the console.
    /// </summary>
    public static IReadOnlyList<ConsoleProfile> SignedIn
    {
        get
        {
            var profiles = new List<ConsoleProfile>();
            for (int user = 0; user < MaxUsers; user++)
            {
                if (Get(user) is { } profile)
                    profiles.Add(profile);
            }
            return profiles;
        }
    }

    /// <summary>
    /// The profile signed in on a controller.
    /// </summary>
    /// <param name="userIndex">The user (0-3).</param>
    /// <returns>The profile, or null when nobody is signed in there, and off the console.</returns>
    public static ConsoleProfile Get(int userIndex)
    {
        if (userIndex < 0 || userIndex >= MaxUsers)
            return null;
        try
        {
            uint state = XamUserGetSigninState((uint)userIndex);
            if (state == 0)
                return null;
            byte* info = stackalloc byte[SigninInfoBytes];
            new Span<byte>(info, SigninInfoBytes).Clear();
            if (XamUserGetSigninInfo((uint)userIndex, 0, info) != 0)
                return null;
            var profile = new ConsoleProfile
            {
                UserIndex = userIndex,
                Xuid = *(ulong*)info,
                IsOnline = state == 2,
                Gamertag = Name(info + NameAt),
            };
            profile.OfflineXuid = XamUserGetSigninInfo((uint)userIndex, OfflineXuidOnly, info) == 0 ? *(ulong*)info : profile.Xuid;
            return profile;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    static string Name(byte* name)
    {
        int length = 0;
        while (length < NameBytes && name[length] != 0)
            length++;
        return Encoding.Latin1.GetString(name, length);
    }

    /// <summary>
    /// Reads the profile's picture: the bytes of a PNG file, 64 pixels a side, for an <c>Avalonia.Media.Imaging.Bitmap</c>.
    /// </summary>
    /// <remarks>
    /// Reads from the profile's storage, so not something for every frame: read it once, on a thread of the app's if
    /// it mustn't hold the UI up.
    /// </remarks>
    /// <returns>The file's bytes, or null when the console gives none: the profile has signed out, or this isn't the
    /// console.</returns>
    public byte[] ReadPicture()
    {
        try
        {
            uint size = 0;
            XamReadTile(GamerPictureTile, 0, 0, (uint)UserIndex, null, &size, null);
            if (size == 0 || size > MaxPictureBytes)
                return null;
            byte[] png = new byte[size];
            fixed (byte* buffer = png)
            {
                if (XamReadTile(GamerPictureTile, 0, 0, (uint)UserIndex, buffer, &size, null) != 0 || size == 0 || size > png.Length)
                    return null;
            }
            return size == png.Length ? png : png.AsSpan(0, (int)size).ToArray();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// The profile's name and controller.
    /// </summary>
    public override string ToString() => $"{Gamertag} (user {UserIndex})";
}
