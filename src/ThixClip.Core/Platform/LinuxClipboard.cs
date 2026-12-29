// LinuxClipboard 1 – a copy from MatLauncher tools/linux/LinuxClipboard.cs (docs/LINUX.md); the same in every app, only the namespace differs
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace ThixClip.Core.Platform;

/// <summary>
/// The clipboard of a Wayland desktop for an app that waits in the background, through the interface such a desktop has for clipboard managers (ext-data-control-v1 and its forerunner from
/// wlroots: Plasma, Sway, Hyprland, COSMIC). Without it these desktops show an X11 program what others copy only while that program has the focus. GNOME has no such interface and passes every
/// copy on to X11: there <see cref="IsThere"/> is false and <c>LinuxDesk</c> does the work. The messages are few, so this class speaks them itself instead of loading libwayland.
/// </summary>
internal static unsafe class LinuxClipboard
{
    // the objects of the connection, in the order they are made: the server wants the numbers without a gap
    private const uint Display = 1, Registry = 2, Asked = 3, Seat = 4, Manager = 5, Device = 6;
    private const string C = "libc", Utf8 = "text/plain;charset=utf-8", Hint = "x-kde-passwordManagerHint", Png = "image/png";

    private static readonly object Beginning = new();
    private static readonly object Gate = new();
    private static readonly Dictionary<uint, List<string>> Offers = []; // what others offer, and in which forms
    private static Socket? _socket;
    private static bool _isTried;
    private static volatile bool _isThere;
    private static uint? _seat;
    private static (uint Name, string Type)? _manager;
    private static uint _next = Device + 1, _offer;
    private static long _changes;
    private static (uint Source, byte[]? Text, byte[]? Png) _own;

    /// <summary>Whether this desktop has the interface.</summary>
    public static bool IsThere
    {
        get
        {
            lock (Beginning)
            {
                if (!_isTried)
                {
                    _isTried = true;
                    Start();
                }
            }

            return _isThere;
        }
    }

    /// <summary>A number that changes with the clipboard.</summary>
    public static long Changes => Interlocked.Read(ref _changes);

    public static LinuxClip Read(bool withPicture)
    {
        uint offer;
        List<string> kinds;
        lock (Gate)
        {
            (offer, kinds) = (_offer, Offers.TryGetValue(_offer, out var offered) ? [.. offered] : []);
        }

        if (kinds.Contains(Hint) && Take(offer, Hint) is { } hint && Encoding.UTF8.GetString(hint) == "secret")
        {
            return new LinuxClip(null, null, true);
        }

        var kind = kinds.Find(one => one.Equals(Utf8, StringComparison.OrdinalIgnoreCase)) ?? kinds.Find(one => one == "UTF8_STRING") ?? kinds.Find(one => one == "text/plain");
        return new LinuxClip(kind is not null && Take(offer, kind) is { } text ? Encoding.UTF8.GetString(text).TrimEnd('\0') : null, withPicture && kinds.Contains(Png) ? Take(offer, Png) : null, false);
    }

    /// <summary>Puts a text or a picture (PNG) on the clipboard; it is there as long as the app runs, or the clipboard manager of the desktop keeps it.</summary>
    public static void Write(string? text, byte[]? png)
    {
        lock (Gate)
        {
            if (!_isThere)
            {
                return;
            }

            var source = _next++;
            _own = (source, text is null ? null : Encoding.UTF8.GetBytes(text), png);
            Send(Manager, 0, -1, Number(source));
            foreach (var kind in (string[])[.. text is null ? [] : (string[])[Utf8, "text/plain", "UTF8_STRING"], .. png is null ? [] : (string[])[Png]])
            {
                Send(source, 0, -1, Words(kind));
            }

            Send(Device, 0, -1, Number(source));
        }
    }

    // ---------------------------------------------------------------- the content of the clipboard

    /// <summary>What another program offers, in one of its forms; null when it is gone meanwhile or its program does not answer within a second.</summary>
    private static byte[]? Take(uint offer, string kind)
    {
        var ends = stackalloc int[2];
        if (pipe2(ends, 0x80000) != 0)
        {
            return null;
        }

        bool isAsked;
        lock (Gate)
        {
            isAsked = _isThere && offer == _offer && Send(offer, 0, ends[1], Words(kind)); // under the lock: an offer that is taken back must not be asked any more
        }

        close(ends[1]);
        using var all = new MemoryStream();
        var part = stackalloc byte[32768];
        var isWhole = false;
        while (isAsked && !isWhole && Wait(ends[0], 1, 1000))
        {
            var count = read(ends[0], part, 32768);
            if (count < 0)
            {
                break;
            }

            isWhole = count == 0;
            all.Write(new ReadOnlySpan<byte>(part, (int)count));
        }

        close(ends[0]);
        return isWhole ? all.ToArray() : null;
    }

    /// <summary>Gives another program what this one put on the clipboard; on a thread of its own, for the other one may be slow.</summary>
    private static void Give(byte[]? content, int file) => ThreadPool.QueueUserWorkItem(_ =>
    {
        fixed (byte* start = content)
        {
            for (var given = 0; content is not null && given < content.Length && Wait(file, 4, 5000);)
            {
                var count = write(file, start + given, (nuint)Math.Min(4096, content.Length - given)); // so much never waits when poll says there is room
                if (count <= 0)
                {
                    break;
                }

                given += (int)count;
            }
        }

        close(file);
    });

    /// <summary>Waits until something can be read (1) from a file or written (4) to it.</summary>
    private static bool Wait(int file, short what, int time)
    {
        var item = new PollItem { File = file, Events = what };
        int count;
        do
        {
            count = poll(&item, 1, time);
        }
        while (count < 0 && Marshal.GetLastPInvokeError() == 4); // a signal came in between

        return count > 0;
    }

    // ---------------------------------------------------------------- the connection

    private static void Start()
    {
        if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is not { Length: > 0 } name)
        {
            return;
        }

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "/", name))); // Combine: a whole path in the name wins
        }
        catch (Exception exception) when (exception is SocketException or ArgumentException)
        {
            socket.Dispose();
            return;
        }

        lock (Gate)
        {
            _socket = socket;
            Send(Display, 1, -1, Number(Registry));
            Send(Display, 0, -1, Number(Asked));
        }

        var isReady = new TaskCompletionSource();
        new Thread(() => Listen(socket, isReady)) { IsBackground = true, Name = "Wayland clipboard" }.Start();
        isReady.Task.Wait(TimeSpan.FromSeconds(3));
    }

    private static void Listen(Socket socket, TaskCompletionSource isReady)
    {
        var buffer = new byte[1 << 17]; // a message has at most 64 KB
        var filled = 0;
        var files = new Queue<int>();
        var isUseful = true;
        while (isUseful && Receive(socket, buffer, ref filled, files))
        {
            var start = 0;
            while (isUseful && filled - start >= 8 && BitConverter.ToInt32(buffer, start + 4) >>> 16 is >= 8 and var size && filled - start >= size)
            {
                lock (Gate)
                {
                    isUseful = Handle(BitConverter.ToUInt32(buffer, start), BitConverter.ToUInt16(buffer, start + 4), buffer.AsSpan(start + 8, size - 8), files);
                }

                start += size;
            }

            filled -= start;
            Buffer.BlockCopy(buffer, start, buffer, 0, filled);
            if (_isThere)
            {
                isReady.TrySetResult();
            }
        }

        lock (Gate)
        {
            _isThere = false;
            _socket = null;
            socket.Dispose();
        }

        isReady.TrySetResult();
    }

    /// <summary>One message of the desktop; false: the connection is of no use (any more).</summary>
    private static bool Handle(uint from, int what, ReadOnlySpan<byte> content, Queue<int> files)
    {
        switch (from, what)
        {
            case (Display, 0): // an error, always the end
            case (Device, 2): // the seat is gone
                return false;
            case (Registry, 0): // something the desktop offers
                var type = Words(content[4..]);
                if (type == "wl_seat")
                {
                    _seat ??= BitConverter.ToUInt32(content);
                }
                else if (type == "ext_data_control_manager_v1" || (type == "zwlr_data_control_manager_v1" && _manager is null)) // the same messages under two names
                {
                    _manager = (BitConverter.ToUInt32(content), type);
                }

                return true;
            case (Asked, 0): // that was all of it
                if (_seat is not { } seat || _manager is not { } manager)
                {
                    return false;
                }

                Send(Registry, 0, -1, Number(seat), Words("wl_seat"), Number(1), Number(Seat));
                Send(Registry, 0, -1, Number(manager.Name), Words(manager.Type), Number(1), Number(Manager));
                _isThere = Send(Manager, 1, -1, Number(Device), Number(Seat));
                return _isThere;
            case (Device, 0): // an offer, its forms follow
                Offers[BitConverter.ToUInt32(content)] = [];
                return true;
            case (Device, 1): // it is on the clipboard now; 0: nothing is
                var offer = BitConverter.ToUInt32(content);
                if (offer != _offer)
                {
                    Forget(_offer);
                }

                _offer = offer;
                Interlocked.Increment(ref _changes);
                return true;
            case (Device, 3): // the selected text (the middle mouse button) is none of our business
                Forget(BitConverter.ToUInt32(content));
                return true;
        }

        if (Offers.TryGetValue(from, out var kinds))
        {
            kinds.Add(Words(content));
        }
        else if (from > Device && what == 0 && files.TryDequeue(out var file)) // another program wants what this one put on the clipboard
        {
            Give(from != _own.Source ? null : Words(content) == Png ? _own.Png : _own.Text, file);
        }
        else if (from > Device && what == 1) // someone else has the clipboard now
        {
            Send(from, 1, -1);
            _own = from == _own.Source ? default : _own;
        }

        return true;
    }

    private static void Forget(uint offer)
    {
        if (Offers.Remove(offer))
        {
            Send(offer, 1, -1);
        }
    }

    // ---------------------------------------------------------------- the messages: whom, length and what, then numbers and words; a file goes beside them

    private static byte[] Number(uint value) => BitConverter.GetBytes(value);

    private static byte[] Words(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var message = new byte[4 + ((bytes.Length + 4) & ~3)]; // with a 0 at the end, filled up to 4 bytes
        BitConverter.TryWriteBytes(message, bytes.Length + 1);
        bytes.CopyTo(message, 4);
        return message;
    }

    private static string Words(ReadOnlySpan<byte> content) => Encoding.UTF8.GetString(content.Slice(4, Math.Max(0, BitConverter.ToInt32(content) - 1)));

    private static bool Send(uint whom, int what, int file, params byte[][] content)
    {
        if (_socket is not { } socket)
        {
            return false;
        }

        var message = (byte[])[.. Number(whom), .. Number((uint)(((8 + content.Sum(part => part.Length)) << 16) | what)), .. content.SelectMany(part => part)];
        var beside = stackalloc long[3];
        (beside[0], ((int*)beside)[2], ((int*)beside)[3], ((int*)beside)[4]) = (20, 1, 1, file); // SCM_RIGHTS with one file
        fixed (byte* start = message)
        {
            var part = new Part { Start = start, Length = (nuint)message.Length };
            var envelope = new Envelope { Parts = &part, PartCount = 1, Beside = file < 0 ? null : beside, BesideLength = file < 0 ? 0u : 24u };
            return sendmsg((int)socket.Handle, &envelope, 0x4000) == message.Length;
        }
    }

    private static bool Receive(Socket socket, byte[] buffer, ref int filled, Queue<int> files)
    {
        var beside = stackalloc byte[256];
        fixed (byte* start = buffer)
        {
            var part = new Part { Start = start + filled, Length = (nuint)(buffer.Length - filled) };
            Envelope envelope;
            nint count;
            do
            {
                envelope = new Envelope { Parts = &part, PartCount = 1, Beside = beside, BesideLength = 256 };
                count = recvmsg((int)socket.Handle, &envelope, 0x40000000);
            }
            while (count < 0 && Marshal.GetLastPInvokeError() == 4); // a signal came in between

            for (var at = beside; count > 0 && at + 16 <= beside + envelope.BesideLength && *(long*)at >= 16; at += (*(long*)at + 7) & ~7)
            {
                for (var file = at + 16; ((int*)at)[2] == 1 && ((int*)at)[3] == 1 && file + 4 <= at + *(long*)at; file += 4)
                {
                    files.Enqueue(*(int*)file);
                }
            }

            filled += (int)Math.Max(0, count);
            return count > 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Part
    {
        public byte* Start;
        public nuint Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Envelope
    {
        public void* Name;
        public uint NameLength;
        public Part* Parts;
        public nuint PartCount;
        public void* Beside;
        public nuint BesideLength;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollItem
    {
        public int File;
        public short Events;
        public short Answer;
    }

    [DllImport(C)] private static extern nint sendmsg(int socket, Envelope* message, int flags);

    [DllImport(C, SetLastError = true)] private static extern nint recvmsg(int socket, Envelope* message, int flags);

    [DllImport(C)] private static extern int pipe2(int* ends, int flags);

    [DllImport(C, SetLastError = true)] private static extern int poll(PollItem* items, nuint count, int timeout);

    [DllImport(C)] private static extern nint read(int file, void* data, nuint count);

    [DllImport(C)] private static extern nint write(int file, void* data, nuint count);

    [DllImport(C)] private static extern int close(int file);
}
