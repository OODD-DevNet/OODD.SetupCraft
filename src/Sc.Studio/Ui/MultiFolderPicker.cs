using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SetupCraft.Studio.Ui
{
    /// <summary>
    /// 路径选择入口：PickFolders 用 Vista 对话框选文件夹（失败回退单选 FolderBrowserDialog）；
    /// PickFilesAndFolders 走自定义 MixedPickerWindow，真正支持文件/文件夹同时勾选（U29）。
    /// </summary>
    public static class MultiFolderPicker
    {
        private const uint FosPickFolders = 0x00000020;
        private const uint FosForceFileSystem = 0x00000040;
        private const uint FosAllowMultiSelect = 0x00000200;
        private const uint FosPathMustExist = 0x00000800;
        private const uint SigdnFileSystemPath = 0x80058000;
        private const int ErrorCancelled = unchecked((int)0x800704C7);

        public static string[] PickFolders(Window owner, string title)
        {
            return Pick(owner, title, true);
        }

        /// <summary>
        /// U29：同一个对话框同时勾选文件与文件夹。
        /// 标准 OpenFileDialog 双击文件夹只能「进入」无法勾选文件夹本身（U27 的混选在回退路径下不成立），
        /// 因此改用自定义窗口：目录项带复选框、跨目录累积勾选、支持拖入。
        /// </summary>
        public static string[] PickFilesAndFolders(Window owner, string title, string initialDir = null)
        {
            MixedPickerWindow dlg = new MixedPickerWindow(owner, title, initialDir);
            return dlg.ShowDialog() == true ? dlg.SelectedPaths : new string[0];
        }

        private static string[] Pick(Window owner, string title, bool foldersOnly)
        {
            object native = null;
            IShellItemArray items = null;
            try
            {
                native = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")));
                IFileDialog dialog = (IFileDialog)native;
                uint options = FosForceFileSystem | FosAllowMultiSelect | FosPathMustExist;
                if (foldersOnly) options |= FosPickFolders;
                dialog.SetOptions(options);
                dialog.SetTitle(title);

                IntPtr hwnd = owner == null ? IntPtr.Zero : new WindowInteropHelper(owner).Handle;
                int hr = ((IModalWindow)native).Show(hwnd);
                if (hr == ErrorCancelled) return new string[0];
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                IFileOpenDialog open = (IFileOpenDialog)native;
                open.GetResults(out items);
                uint count;
                items.GetCount(out count);
                List<string> paths = new List<string>();
                for (uint i = 0; i < count; i++)
                {
                    IShellItem item;
                    items.GetItemAt(i, out item);
                    if (item == null) continue;
                    try
                    {
                        IntPtr ptr;
                        item.GetDisplayName(SigdnFileSystemPath, out ptr);
                        if (ptr != IntPtr.Zero)
                        {
                            string path = Marshal.PtrToStringUni(ptr);
                            Marshal.FreeCoTaskMem(ptr);
                            if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
                        }
                    }
                    finally { Marshal.ReleaseComObject(item); }
                }
                return paths.ToArray();
            }
            catch
            {
                return PickFoldersFallback(title);
            }
            finally
            {
                if (items != null && Marshal.IsComObject(items)) Marshal.ReleaseComObject(items);
                if (native != null && Marshal.IsComObject(native)) Marshal.ReleaseComObject(native);
            }
        }

        private static string[] PickFoldersFallback(string title)
        {
            System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog
            { Description = title + "（当前系统仅支持单选，也可把多个文件夹直接拖进列表）" };
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                return new string[] { dlg.SelectedPath };
            return new string[0];
        }

        [ComImport, Guid("b4db1657-70d7-485e-8e3e-6fcb5a5c1802"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IModalWindow
        {
            [PreserveSig]
            int Show(IntPtr hwndOwner);
        }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog : IModalWindow
        {
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(ref uint piFileTypeIndex);
            void GetFileTypeIndex(out uint piFileTypeIndex);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IntPtr psi);
            void SetFolder(IntPtr psi);
            void GetFolder(out IntPtr ppsi);
            void GetCurrentSelection(out IntPtr ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName(out IntPtr pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetResult(out IntPtr ppsi);
            void AddPlace(IntPtr psi, uint fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport, Guid("c0b4e2f3-ba21-4773-8dba-335ec946eb8b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog : IFileDialog
        {
            void GetResults(out IShellItemArray ppenum);
            void GetSelectedItems(out IShellItemArray ppsai);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, out IntPtr ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IntPtr psi, uint hint, out int piOrder);
        }

        [ComImport, Guid("b63e6d5e-59df-455a-b6ed-214e4c7431d0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemArray
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetPropertyStore(uint flags, ref Guid riid, out IntPtr ppv);
            void GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
            void GetCount(out uint pdwCount);
            void GetItemAt(uint dwIndex, out IShellItem ppsi);
            void EnumItems(out IntPtr ppenumShellItems);
        }
    }
}
