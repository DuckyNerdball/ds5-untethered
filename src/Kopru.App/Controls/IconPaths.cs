// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Media;

namespace Kopru.App.Controls;

// Line icons on a 24x24 grid, drawn with a stroke (see the Path.icon and Border.iconTile styles).
public static class IconPaths
{
	public static Geometry Pulse { get; } = Geometry.Parse("M2,12 H6 L9,5 L13,19 L16,10 L18,12 H22");
	public static Geometry Bridge { get; } = Geometry.Parse("M9,15 L15,9 M10.5,6.5 L12.5,4.5 C14.4,2.6 17.6,2.6 19.5,4.5 C21.4,6.4 21.4,9.6 19.5,11.5 L17.5,13.5 M13.5,17.5 L11.5,19.5 C9.6,21.4 6.4,21.4 4.5,19.5 C2.6,17.6 2.6,14.4 4.5,12.5 L6.5,10.5");
	public static Geometry Haptics { get; } = Geometry.Parse("M2,12 H4.5 M7,8 V16 M10,4.5 V19.5 M13,8 V16 M16,6 V18 M19,10 V14 M21.5,12 H22");
	public static Geometry Gamepad { get; } = Geometry.Parse("M7.5,6 H16.5 C19,6 20.4,7.6 21,10.2 L22,15.5 C22.5,18 20.6,19.6 18.8,18.4 L16.2,15.8 H7.8 L5.2,18.4 C3.4,19.6 1.5,18 2,15.5 L3,10.2 C3.6,7.6 5,6 7.5,6 Z M7,9.5 V12.5 M5.5,11 H8.5 M16,10 L16.01,10 M17.8,12 L17.81,12");
	// The controller's own speaker (the Sound part's controller row): a smaller gamepad with sound waves above its right side,
	// so it differs from the plain gamepad of the navigation and the controller type; and the same struck through.
	public static Geometry GamepadSound { get; } = Geometry.Parse("M5.7,9.68 H11.82 C13.52,9.68 14.47,10.77 14.88,12.54 L15.56,16.14 C15.9,17.84 14.61,18.93 13.38,18.11 L11.62,16.34 H5.9 L4.14,18.11 C2.91,18.93 1.62,17.84 1.96,16.14 L2.64,12.54 C3.05,10.77 4,9.68 5.7,9.68 Z M5.36,12.06 V14.1 M4.34,13.08 H6.38 M11.48,12.4 L11.49,12.4 M12.7,13.76 L12.71,13.76 M18,5.5 C19.1,6.7 19.1,8.8 18,10 M20.5,3.5 C22.6,5.6 22.6,9.9 20.5,12");
	public static Geometry GamepadSoundMuted { get; } = Geometry.Parse("M5.7,9.68 H11.82 C13.52,9.68 14.47,10.77 14.88,12.54 L15.56,16.14 C15.9,17.84 14.61,18.93 13.38,18.11 L11.62,16.34 H5.9 L4.14,18.11 C2.91,18.93 1.62,17.84 1.96,16.14 L2.64,12.54 C3.05,10.77 4,9.68 5.7,9.68 Z M5.36,12.06 V14.1 M4.34,13.08 H6.38 M11.48,12.4 L11.49,12.4 M12.7,13.76 L12.71,13.76 M18,5.5 C19.1,6.7 19.1,8.8 18,10 M20.5,3.5 C22.6,5.6 22.6,9.9 20.5,12 M3,3 L21,21");
	// Headphones in the controller's jack (the controller row then sets their volume), and the same struck through.
	public static Geometry Headphones { get; } = Geometry.Parse("M4,15 V12 C4,7.6 7.6,4 12,4 C16.4,4 20,7.6 20,12 V15 M4,14 H7 V20 H5.5 C4.7,20 4,19.3 4,18.5 Z M20,14 H17 V20 H18.5 C19.3,20 20,19.3 20,18.5 Z");
	public static Geometry HeadphonesMuted { get; } = Geometry.Parse("M4,15 V12 C4,7.6 7.6,4 12,4 C16.4,4 20,7.6 20,12 V15 M4,14 H7 V20 H5.5 C4.7,20 4,19.3 4,18.5 Z M20,14 H17 V20 H18.5 C19.3,20 20,19.3 20,18.5 Z M3,3 L21,21");
	public static Geometry Bolt { get; } = Geometry.Parse("M13,2.5 L4.5,13.5 H11.5 L10.5,21.5 L19.5,10 H12.5 Z");
	public static Geometry Sliders { get; } = Geometry.Parse("M4,7 H20 M4,17 H20 M9,4.5 V9.5 M15,14.5 V19.5");
	public static Geometry Trigger { get; } = Geometry.Parse("M8,21 V11 C8,6.5 9.8,4 12,4 C14.2,4 16,6.5 16,11 V21 M8,13 C10.5,11.8 13.5,11.8 16,13");
	public static Geometry Light { get; } = Geometry.Parse("M12,9 A3,3 0 1 1 11.99,9 Z M12,2.5 V5 M12,19 V21.5 M2.5,12 H5 M19,12 H21.5 M5.3,5.3 L7,7 M17,17 L18.7,18.7 M5.3,18.7 L7,17 M17,7 L18.7,5.3");
	public static Geometry Left { get; } = Geometry.Parse("M10,5 L3,12 L10,19 M3,12 H14 M17,8 V16 M20.5,10 V14");
	public static Geometry Right { get; } = Geometry.Parse("M14,5 L21,12 L14,19 M21,12 H10 M7,8 V16 M3.5,10 V14");
	public static Geometry Power { get; } = Geometry.Parse("M12,3 V11 M6.6,6.6 A7.5,7.5 0 1 0 17.4,6.6");
	public static Geometry Check { get; } = Geometry.Parse("M4.5,12.5 L9.5,17.5 L19.5,6.5");
	public static Geometry Leaf { get; } = Geometry.Parse("M5,19 C5,10.5 10,5 19,5 C19,13.5 13.5,19 5,19 Z M5,19 L12.5,11.5");
	public static Geometry Mouse { get; } = Geometry.Parse("M12,3 C15.6,3 18,5.4 18,9 V15 C18,18.6 15.6,21 12,21 C8.4,21 6,18.6 6,15 V9 C6,5.4 8.4,3 12,3 Z M12,6.5 V9.5");
	public static Geometry Speaker { get; } = Geometry.Parse("M4,9.5 H7.5 L12,5.5 V18.5 L7.5,14.5 H4 Z M15.5,9.2 C16.6,10.8 16.6,13.2 15.5,14.8 M18.5,6.5 C20.8,9.6 20.8,14.4 18.5,17.5");
	// The speaker with a cross instead of its waves: muted.
	public static Geometry SpeakerMuted { get; } = Geometry.Parse("M4,9.5 H7.5 L12,5.5 V18.5 L7.5,14.5 H4 Z M15.5,9.5 L20.5,14.5 M20.5,9.5 L15.5,14.5");
	public static Geometry Microphone { get; } = Geometry.Parse("M12,3 C13.7,3 15,4.3 15,6 V11.5 C15,13.2 13.7,14.5 12,14.5 C10.3,14.5 9,13.2 9,11.5 V6 C9,4.3 10.3,3 12,3 Z M5.5,11 C5.5,14.8 8.4,17.5 12,17.5 C15.6,17.5 18.5,14.8 18.5,11 M12,17.5 V21 M9,21 H15");
	// The microphone with a slash through it: muted.
	public static Geometry MicrophoneMuted { get; } = Geometry.Parse("M12,3 C13.7,3 15,4.3 15,6 V11.5 C15,13.2 13.7,14.5 12,14.5 C10.3,14.5 9,13.2 9,11.5 V6 C9,4.3 10.3,3 12,3 Z M5.5,11 C5.5,14.8 8.4,17.5 12,17.5 C15.6,17.5 18.5,14.8 18.5,11 M12,17.5 V21 M9,21 H15 M4,4 L20,20");
	// Three faders on their tracks: the volume mixer.
	public static Geometry Mixer { get; } = Geometry.Parse("M6,4 V20 M12,4 V20 M18,4 V20 M4,15 H8 M10,8 H14 M16,12 H20");
	// The controller's mic button: a pill-shaped button with its light line.
	// The mic button lit: its pill with short rays above.
	public static Geometry MicLed { get; } = Geometry.Parse("M7,11 H17 C19.2,11 21,12.8 21,15 C21,17.2 19.2,19 17,19 H7 C4.8,19 3,17.2 3,15 C3,12.8 4.8,11 7,11 Z M9.5,15 H14.5 M12,3 V7 M6.5,4.5 L8,7.5 M17.5,4.5 L16,7.5");
	public static Geometry MicButton { get; } = Geometry.Parse("M7,8 H17 C19.2,8 21,9.8 21,12 C21,14.2 19.2,16 17,16 H7 C4.8,16 3,14.2 3,12 C3,9.8 4.8,8 7,8 Z M9.5,12 H14.5");
	public static Geometry Profile { get; } = Geometry.Parse("M12,4 A4,4 0 1 1 11.99,4 Z M4.5,20.5 C5.3,16.6 8.3,14.5 12,14.5 C15.7,14.5 18.7,16.6 19.5,20.5");
	public static Geometry Pencil { get; } = Geometry.Parse("M4.5,19.5 L5.3,15.7 L15.6,5.4 C16.4,4.6 17.8,4.6 18.6,5.4 C19.4,6.2 19.4,7.6 18.6,8.4 L8.3,18.7 Z M13.8,7.2 L16.8,10.2");
	// Command-key loops: button-combo shortcuts.
	public static Geometry Shortcut { get; } = Geometry.Parse("M9,9 H15 V15 H9 Z M9,9 H6.5 A2.5,2.5 0 1 1 9,6.5 Z M15,9 V6.5 A2.5,2.5 0 1 1 17.5,9 Z M15,15 H17.5 A2.5,2.5 0 1 1 15,17.5 Z M9,15 V17.5 A2.5,2.5 0 1 1 6.5,15 Z");
	// An arrow pointing back: back to the game.
	public static Geometry Back { get; } = Geometry.Parse("M10,5.5 L3.5,12 L10,18.5 M4,12 H20.5");
	public static Geometry ChevronRight { get; } = Geometry.Parse("M9.5,6 L15.5,12 L9.5,18");
	// A folder: a file to choose (a game's start file).
	public static Geometry Folder { get; } = Geometry.Parse("M3.5,7 C3.5,5.9 4.4,5 5.5,5 H9.5 L11.5,7.5 H18.5 C19.6,7.5 20.5,8.4 20.5,9.5 V17 C20.5,18.1 19.6,19 18.5,19 H5.5 C4.4,19 3.5,18.1 3.5,17 Z");
	// A plus: add (the custom colour swatch before its first use).
	public static Geometry Plus { get; } = Geometry.Parse("M12,6 V18 M6,12 H18");
	// A minus: lower (the Sound rows' step buttons).
	public static Geometry Minus { get; } = Geometry.Parse("M6,12 H18");
	// A cross: remove.
	public static Geometry Cross { get; } = Geometry.Parse("M7,7 L17,17 M17,7 L7,17");
	// A screen on a stand: the game (a program on the PC), in the game panel's settings chain.
	public static Geometry Screen { get; } = Geometry.Parse("M3.5,5 H20.5 V16 H3.5 Z M12,16 V19.5 M8.5,19.5 H15.5");
	// A heart outline: support (GitHub Sponsors).
	public static Geometry Heart { get; } = Geometry.Parse("M12,19.5 C12,19.5 3.5,14.6 3.5,9 C3.5,6.4 5.4,4.5 7.9,4.5 C9.7,4.5 11.2,5.5 12,7.1 C12.8,5.5 14.3,4.5 16.1,4.5 C18.6,4.5 20.5,6.4 20.5,9 C20.5,14.6 12,19.5 12,19.5 Z");
	// A five-pointed star outline: star the project on GitHub.
	public static Geometry Star { get; } = Geometry.Parse("M12,3.5 L14.6,8.9 L20.5,9.6 L16.1,13.6 L17.3,19.5 L12,16.6 L6.7,19.5 L7.9,13.6 L3.5,9.6 L9.4,8.9 Z");
	// The Bluetooth rune: the link over the radio (the connection lines on the Overview and in the sidebar).
	public static Geometry Bluetooth { get; } = Geometry.Parse("M7,7.5 L17,16.5 L12,21 V3 L17,7.5 L7,16.5");
	// A USB plug on its cable: the link over the USB cable.
	public static Geometry Cable { get; } = Geometry.Parse("M9.5,3 H14.5 V7.5 H9.5 Z M7.5,7.5 H16.5 V12.5 C16.5,15 14.5,17 12,17 C9.5,17 7.5,15 7.5,12.5 Z M12,17 V21.5");
	// The controller's ø button the way the texts and the drawing show it: a ring with a slash.
	public static Geometry PsButton { get; } = Geometry.Parse("M12,6 A6,6 0 1 1 11.99,6 Z M6.5,18.5 L17.5,5.5");
	public static Geometry Battery { get; } = Geometry.Parse("M4,7.5 H17 C18.1,7.5 19,8.4 19,9.5 V14.5 C19,15.6 18.1,16.5 17,16.5 H4 C2.9,16.5 2,15.6 2,14.5 V9.5 C2,8.4 2.9,7.5 4,7.5 Z M22,10.5 V13.5 M5.5,10.5 V13.5 M9,10.5 V13.5");
}
