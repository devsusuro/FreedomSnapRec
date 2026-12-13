using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
namespace FreedomSnapRec;
// Driver-owned property pages. Property values are managed by Windows/the driver, not the INI.
internal static class WebcamCameraSettings
{
 [ComImport,Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface ICreateDevEnum{[PreserveSig]int CreateClassEnumerator(ref Guid category,out IEnumMoniker? devices,int flags);}
 [StructLayout(LayoutKind.Sequential)]struct PageIds{public int Count;public IntPtr Values;}
 [ComImport,Guid("B196B28B-BAB4-101A-B69C-00AA00341D07"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface ISpecifyPropertyPages{[PreserveSig]int GetPages(out PageIds pages);}
 [DllImport("oleaut32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
 static extern int OleCreatePropertyFrame(IntPtr owner,int x,int y,string caption,int count,[MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.IUnknown)]object[] objects,int pageCount,IntPtr pageIds,int locale,int reserved,IntPtr reservedPointer);
 static void Release(object? value){if(value is not null&&Marshal.IsComObject(value))Marshal.ReleaseComObject(value);}
 static object? Bind(WebcamDevice selected)
 {
  object? enumerator=null;IEnumMoniker? list=null;
  try
  {
   enumerator=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86"),true)!);var category=new Guid("860BB310-5D01-11D0-BD3B-00A0C911CE86");
   int hr=((ICreateDevEnum)enumerator!).CreateClassEnumerator(ref category,out list,0);if(hr==1||list is null)return null;Marshal.ThrowExceptionForHR(hr);
   var items=new IMoniker[1];while(list.Next(1,items,IntPtr.Zero)==0)
   {
    var moniker=items[0];try{moniker.GetDisplayName(null!,null,out var id);if(!string.Equals(id,selected.Id,StringComparison.OrdinalIgnoreCase)&&!string.Equals(id.Replace(':','_'),selected.Id,StringComparison.OrdinalIgnoreCase))continue;var unknown=new Guid("00000000-0000-0000-C000-000000000046");moniker.BindToObject(null!,null,ref unknown,out var filter);return filter;}finally{Release(moniker);}
   }
   return null;
  }
  finally{Release(list);Release(enumerator);}
 }
 internal static Guid[] Pages(WebcamDevice device)
 {
  object? filter=null;PageIds pages=default;
  try{filter=Bind(device);if(filter is not ISpecifyPropertyPages properties)return [];Marshal.ThrowExceptionForHR(properties.GetPages(out pages));return Enumerable.Range(0,pages.Count).Select(i=>Marshal.PtrToStructure<Guid>(IntPtr.Add(pages.Values,i*Marshal.SizeOf<Guid>()))).ToArray();}
  finally{if(pages.Values!=IntPtr.Zero)Marshal.FreeCoTaskMem(pages.Values);Release(filter);}
 }
 internal static bool Supported(WebcamDevice device){try{return Pages(device).Length>0;}catch(Exception e)when(e is COMException or UnauthorizedAccessException or InvalidCastException or TypeLoadException or NotSupportedException){return false;}}
 internal static void Show(Form owner,WebcamDevice device)
 {
  object? filter=null;PageIds pages=default;
  try
  {
   filter=Bind(device);if(filter is not ISpecifyPropertyPages properties)throw new NotSupportedException(L.T("webcam.cameraUnsupported"));Marshal.ThrowExceptionForHR(properties.GetPages(out pages));if(pages.Count==0)throw new NotSupportedException(L.T("webcam.cameraUnsupported"));
   Marshal.ThrowExceptionForHR(OleCreatePropertyFrame(owner.Handle,0,0,device.Name,1,[filter],pages.Count,pages.Values,0,0,IntPtr.Zero));
  }
  finally{if(pages.Values!=IntPtr.Zero)Marshal.FreeCoTaskMem(pages.Values);Release(filter);}
 }
}
