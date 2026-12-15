using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Advertises the companion API as DNS-SD service <c>_lynk._tcp</c> using the Windows native
/// mDNS API (dnsapi.dll), so no second responder competes for UDP 5353. TXT records carry only
/// the host id and the API major version, never anything secret.
/// </summary>
public sealed class DnsSdAdvertiser : IDisposable
{
    public const string ServiceType = "_lynk._tcp";
    private const uint DnsRequestPending = 9506;

    private readonly ILogger<DnsSdAdvertiser>? _logger;
    private IntPtr _instance;
    private REGISTER_REQUEST _request;
    private readonly RegisterComplete _callback;
    private bool _registered;

    public DnsSdAdvertiser(ILogger<DnsSdAdvertiser>? logger = null)
    {
        _logger = logger;
        _callback = OnComplete;
    }

    /// <summary>Registers the service. Returns false (and logs) when Windows refuses; discovery is best effort.</summary>
    public bool Start(string instanceName, int port, string hostId, string apiMajor, IPAddress? ipv4)
    {
        Stop();
        try
        {
            var safeName = new string(instanceName.Where(c => !char.IsControl(c) && c != '.').ToArray());
            var host = Environment.MachineName + ".local";
            var ip = IntPtr.Zero;
            if (ipv4 is { AddressFamily: System.Net.Sockets.AddressFamily.InterNetwork })
            {
                ip = Marshal.AllocHGlobal(4);
                Marshal.Copy(ipv4.GetAddressBytes(), 0, ip, 4); // IP4_ADDRESS is stored in network byte order
            }

            string[] keys = ["id", "api"];
            string[] values = [hostId, apiMajor];
            _instance = DnsServiceConstructInstance($"{safeName}.{ServiceType}.local", host, ip, IntPtr.Zero,
                (ushort)port, 0, 0, (uint)keys.Length, keys, values);
            if (ip != IntPtr.Zero) Marshal.FreeHGlobal(ip);
            if (_instance == IntPtr.Zero)
            {
                _logger?.LogWarning("mDNS: could not construct the service instance");
                return false;
            }

            _request = new REGISTER_REQUEST
            {
                Version = 1,
                InterfaceIndex = 0,
                pServiceInstance = _instance,
                pRegisterCompletionCallback = Marshal.GetFunctionPointerForDelegate(_callback),
            };
            var status = DnsServiceRegister(ref _request, IntPtr.Zero);
            if (status != DnsRequestPending && status != 0)
            {
                _logger?.LogWarning("mDNS: DnsServiceRegister failed with status {Status}", status);
                DnsServiceFreeInstance(_instance);
                _instance = IntPtr.Zero;
                return false;
            }
            _registered = true;
            _logger?.LogInformation("mDNS: advertising {Name} on port {Port}", safeName, port);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            _logger?.LogWarning(ex, "mDNS: native API unavailable");
            return false;
        }
    }

    public void Stop()
    {
        if (_registered)
        {
            DnsServiceDeRegister(ref _request, IntPtr.Zero);
            _registered = false;
        }
        if (_instance != IntPtr.Zero)
        {
            DnsServiceFreeInstance(_instance);
            _instance = IntPtr.Zero;
        }
    }

    public void Dispose() => Stop();

    private void OnComplete(uint status, IntPtr context, IntPtr instance)
        => _logger?.LogInformation("mDNS: registration completed with status {Status}", status);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void RegisterComplete(uint status, IntPtr context, IntPtr instance);

    [StructLayout(LayoutKind.Sequential)]
    private struct REGISTER_REQUEST
    {
        public uint Version;
        public uint InterfaceIndex;
        public IntPtr pServiceInstance;
        public IntPtr pRegisterCompletionCallback;
        public IntPtr pQueryContext;
        public IntPtr hCredentials;
        public int unicastEnabled;
    }

    [DllImport("dnsapi.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DnsServiceConstructInstance(string serviceName, string hostName, IntPtr ip4, IntPtr ip6,
        ushort port, ushort priority, ushort weight, uint propertyCount,
        [In, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] keys,
        [In, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] values);

    [DllImport("dnsapi.dll")]
    private static extern uint DnsServiceRegister(ref REGISTER_REQUEST request, IntPtr cancel);

    [DllImport("dnsapi.dll")]
    private static extern uint DnsServiceDeRegister(ref REGISTER_REQUEST request, IntPtr cancel);

    [DllImport("dnsapi.dll")]
    private static extern void DnsServiceFreeInstance(IntPtr instance);
}
