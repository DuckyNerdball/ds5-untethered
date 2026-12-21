// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Kopru.Core.Audio;

// The apps with sound on the default output, from the documented Core Audio session API (IAudioSessionManager2 on the
// default render endpoint, IAudioSessionControl2, ISimpleAudioVolume). One entry per program: every session of one exe
// is listed, set and muted together; Windows' own sounds are one "system" entry. Read on one background worker (MTA);
// while watched (the mixer is open) the list is read again every second, so apps that start or stop playing show up
// without a notification callback per session. Expired sessions (the app closed its stream) are left out.
[SupportedOSPlatform("windows")]
public sealed class WindowsAppAudioSessions : IAppAudioSessions
{
	public const string SystemKey = "system";

	private static readonly Guid EnumeratorClsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
	private static readonly Guid SessionManager2Iid = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
	private const int ClsctxAll = 23;
	private const int StateActive = 1;
	private const int StateExpired = 2;

	private readonly SerialWorker worker = new("app audio");
	private readonly Dictionary<int, (string Path, string Name)> processes = [];
	private IReadOnlyList<AppAudioSession> sessions = [];
	private Timer? timer;
	private int watchers;

	public IReadOnlyList<AppAudioSession> Sessions => Volatile.Read(ref sessions);

	public event Action? Changed;

	// The mixer is open (true) or closed: read now and every second while open.
	public void Watch(bool on)
	{
		lock (processes)
		{
			watchers = Math.Max(0, watchers + (on ? 1 : -1));
			timer?.Dispose();
			timer = watchers > 0 ? new Timer(_ => worker.Post(Refresh), null, TimeSpan.Zero, TimeSpan.FromSeconds(1)) : null;
		}
	}

	public void RefreshNow() => worker.Post(Refresh);

	// A drag sends many: while one waits for the worker only the latest level per app is set.
	public void SetVolume(string key, float level)
	{
		bool queue;
		lock (pending)
		{
			queue = !pending.ContainsKey(key);
			pending[key] = Math.Clamp(level, 0f, 1f);
		}
		if (!queue)
		{
			return;
		}
		worker.Post(() =>
		{
			float next;
			lock (pending)
			{
				next = pending[key];
				pending.Remove(key);
			}
			Guid context = Guid.Empty;
			ForEach(key, v => v.SetMasterVolume(next, ref context));
			Refresh();
		});
	}

	private readonly Dictionary<string, float> pending = [];

	public void SetMute(string key, bool muted) => worker.Post(() =>
	{
		Guid context = Guid.Empty;
		ForEach(key, v => v.SetMute(muted, ref context));
		Refresh();
	});

	private void Refresh()
	{
		List<AppAudioSession> next = [];
		try
		{
			foreach ((string key, string name, string? path, ISimpleAudioVolume volume, bool active, bool system) in Read())
			{
				float level = volume.GetMasterVolume(out float l) == 0 ? l : 1f;
				bool muted = volume.GetMute(out bool m) == 0 && m;
				int at = next.FindIndex(s => s.Key == key);
				if (at < 0)
				{
					next.Add(new AppAudioSession(key, name, path, level, muted, active, system));
				}
				else if (active && !next[at].IsPlaying)
				{
					next[at] = next[at] with { IsPlaying = true };
				}
			}
		}
		catch (Exception e) when (e is COMException or InvalidCastException)
		{
			// No default output (or it went away): no apps.
		}
		IReadOnlyList<AppAudioSession> before = Sessions;
		if (!before.SequenceEqual(next))
		{
			Volatile.Write(ref sessions, next);
			Changed?.Invoke();
		}
	}

	private void ForEach(string key, Func<ISimpleAudioVolume, int> set)
	{
		try
		{
			foreach ((string k, _, _, ISimpleAudioVolume volume, _, _) in Read())
			{
				if (k == key)
				{
					set(volume);
				}
			}
		}
		catch (Exception e) when (e is COMException or InvalidCastException)
		{
			Diagnostics.AppLog.Write($"mixer: could not change an app's volume ({e.GetType().Name})");
		}
	}

	private IEnumerable<(string Key, string Name, string? Path, ISimpleAudioVolume Volume, bool Active, bool System)> Read()
	{
		var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClsid, true)!)!;
		Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 1, out IMMDevice? device));
		Guid iid = SessionManager2Iid;
		Marshal.ThrowExceptionForHR(device!.Activate(ref iid, ClsctxAll, IntPtr.Zero, out object o));
		var manager = (IAudioSessionManager2)o;
		Marshal.ThrowExceptionForHR(manager.GetSessionEnumerator(out IAudioSessionEnumerator list));
		Marshal.ThrowExceptionForHR(list.GetCount(out int count));
		for (int i = 0; i < count; i++)
		{
			if (list.GetSession(i, out IAudioSessionControl2? control) != 0 || control == null)
			{
				continue;
			}
			if (control.GetState(out int state) != 0 || state == StateExpired)
			{
				continue;
			}
			bool system = control.IsSystemSoundsSession() == 0;
			string key;
			string name;
			string? path = null;
			if (system)
			{
				key = SystemKey;
				name = "System Sounds";
			}
			else
			{
				if (control.GetProcessId(out uint pid) != 0 || pid == 0 || Describe((int)pid) is not { } process)
				{
					continue;
				}
				(path, name) = process;
				key = path.ToUpperInvariant();
			}
			// A session whose volume can't be reached is left out.
			if (control is not ISimpleAudioVolume volume)
			{
				continue;
			}
			yield return (key, name, path, volume, state == StateActive, system);
		}
	}

	// The exe's path and its product name (the file description, else the file name), cached per process id.
	private (string Path, string Name)? Describe(int pid)
	{
		lock (processes)
		{
			if (processes.TryGetValue(pid, out var known))
			{
				return known;
			}
		}
		string? path = ImagePath(pid);
		if (path == null)
		{
			return null;
		}
		string name = Path.GetFileNameWithoutExtension(path);
		try
		{
			if (FileVersionInfo.GetVersionInfo(path).FileDescription is { Length: > 0 } description && description.Trim().Length > 0)
			{
				name = description.Trim();
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileNotFoundException)
		{
			// The file name then.
		}
		lock (processes)
		{
			if (processes.Count > 256)
			{
				processes.Clear();
			}
			processes[pid] = (path, name);
		}
		return (path, name);
	}

	private static string? ImagePath(int pid)
	{
		IntPtr handle = OpenProcess(0x1000, false, pid);
		if (handle == IntPtr.Zero)
		{
			return null;
		}
		try
		{
			var buffer = new char[1024];
			int size = buffer.Length;
			return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
		}
		finally
		{
			CloseHandle(handle);
		}
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern IntPtr OpenProcess(int access, bool inherit, int pid);

	[DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	private static extern bool QueryFullProcessImageName(IntPtr process, int flags, [Out] char[] name, ref int size);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(IntPtr handle);

	[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IMMDeviceEnumerator
	{
		[PreserveSig]
		int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);

		[PreserveSig]
		int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);
	}

	[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IMMDevice
	{
		[PreserveSig]
		int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
	}

	[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioSessionManager2
	{
		[PreserveSig]
		int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);

		[PreserveSig]
		int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);

		[PreserveSig]
		int GetSessionEnumerator(out IAudioSessionEnumerator list);
	}

	[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioSessionEnumerator
	{
		[PreserveSig]
		int GetCount(out int count);

		[PreserveSig]
		int GetSession(int index, out IAudioSessionControl2? session);
	}

	// IAudioSessionControl's nine methods, then IAudioSessionControl2's own.
	[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioSessionControl2
	{
		[PreserveSig]
		int GetState(out int state);

		[PreserveSig]
		int GetDisplayName(out IntPtr name);

		[PreserveSig]
		int SetDisplayName(IntPtr name, IntPtr context);

		[PreserveSig]
		int GetIconPath(out IntPtr path);

		[PreserveSig]
		int SetIconPath(IntPtr path, IntPtr context);

		[PreserveSig]
		int GetGroupingParam(out Guid grouping);

		[PreserveSig]
		int SetGroupingParam(IntPtr grouping, IntPtr context);

		[PreserveSig]
		int RegisterAudioSessionNotification(IntPtr events);

		[PreserveSig]
		int UnregisterAudioSessionNotification(IntPtr events);

		[PreserveSig]
		int GetSessionIdentifier(out IntPtr id);

		[PreserveSig]
		int GetSessionInstanceIdentifier(out IntPtr id);

		[PreserveSig]
		int GetProcessId(out uint pid);

		// S_OK (0) for the system sounds session, S_FALSE (1) otherwise.
		[PreserveSig]
		int IsSystemSoundsSession();
	}

	[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISimpleAudioVolume
	{
		[PreserveSig]
		int SetMasterVolume(float level, ref Guid context);

		[PreserveSig]
		int GetMasterVolume(out float level);

		[PreserveSig]
		int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);

		[PreserveSig]
		int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
	}
}
