using System;
using System.Runtime.InteropServices;
using MediaColor = System.Windows.Media.Color;

namespace ExplorerTemplate.WorkspaceAdmin;

/// <summary>
/// Opens the native Windows color chooser without enabling Windows Forms in the WPF application.
/// </summary>
internal static class NativeColorDialog
{
    private const uint ChooseColorRgbInit = 0x00000001;

    public static bool TryChoose(MediaColor initialColor, IntPtr ownerHandle, out string selectedColorValue)
    {
        selectedColorValue = string.Empty;
        IntPtr customColors = Marshal.AllocHGlobal(16 * sizeof(uint));

        try
        {
            for (int i = 0; i < 16; i++)
                Marshal.WriteInt32(customColors, i * sizeof(uint), 0);

            var data = new ChooseColorData
            {
                StructSize = (uint)Marshal.SizeOf<ChooseColorData>(),
                Owner = ownerHandle,
                InitialColor = ToColorRef(initialColor),
                CustomColors = customColors,
                Flags = ChooseColorRgbInit
            };

            if (!ChooseColorW(ref data))
                return false;

            uint colorRef = data.InitialColor;
            byte red = (byte)(colorRef & 0xFF);
            byte green = (byte)((colorRef >> 8) & 0xFF);
            byte blue = (byte)((colorRef >> 16) & 0xFF);
            selectedColorValue = $"#{initialColor.A:X2}{red:X2}{green:X2}{blue:X2}";
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(customColors);
        }
    }

    private static uint ToColorRef(MediaColor color) =>
        (uint)(color.R | (color.G << 8) | (color.B << 16));

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "ChooseColorW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChooseColorW(ref ChooseColorData chooseColor);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ChooseColorData
    {
        public uint StructSize;
        public IntPtr Owner;
        public IntPtr Instance;
        public uint InitialColor;
        public IntPtr CustomColors;
        public uint Flags;
        public IntPtr CustomData;
        public IntPtr Hook;
        public IntPtr TemplateName;
    }
}
