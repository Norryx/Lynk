namespace Lynk.PC.Core;

/// <summary>What a magic packet needs: the adapter's hardware address and its subnet's broadcast address.</summary>
public sealed record WakeTarget(string Mac, string Broadcast);
