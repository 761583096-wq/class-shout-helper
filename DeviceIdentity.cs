using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;

namespace ClassShout
{
    // 开机还原环境下，班级电脑每次重启都回到初始状态，配置文件会丢失。
    // 参考开源项目 zhouqingge0909/class-assistant 的"桌面云自动认班"：
    // 客户端上报本机物理网卡 MAC，云端保存 MAC→班级 的绑定关系，重启后自动回到原班级。
    public static class DeviceIdentity
    {
        public static List<string> GetPhysicalMacs()
        {
            var result = new List<string>();
            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                        string description = (nic.Description ?? "") + " " + (nic.Name ?? "");
                        // 跳过常见虚拟网卡，避免 MAC 随系统重装变化导致认班失效。
                        if (description.IndexOf("virtual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            description.IndexOf("vmware", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            description.IndexOf("hyper-v", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            description.IndexOf("loopback", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        var address = nic.GetPhysicalAddress();
                        if (address == null) continue;
                        byte[] bytes = address.GetAddressBytes();
                        if (bytes == null || bytes.Length != 6) continue;
                        if (bytes.All(b => b == 0)) continue;
                        string mac = string.Join("-", bytes.Select(b => b.ToString("X2")).ToArray());
                        if (!result.Contains(mac)) result.Add(mac);
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                Logger.Write("读取网卡 MAC 失败：" + ex.Message);
            }
            // 有线网卡优先，保证无线网卡开关变化时主 MAC 稳定。
            return result;
        }

        public static string GetPrimaryMac()
        {
            try
            {
                var nics = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .Where(n => !IsVirtual(n))
                    .ToList();
                foreach (var nic in nics.Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet))
                {
                    string mac = Format(nic);
                    if (mac != null) return mac;
                }
                var all = GetPhysicalMacs();
                return all.Count > 0 ? all[0] : "";
            }
            catch
            {
                var all = GetPhysicalMacs();
                return all.Count > 0 ? all[0] : "";
            }
        }

        public static string GetHostName()
        {
            try { return Environment.MachineName; }
            catch { return ""; }
        }

        private static bool IsVirtual(NetworkInterface nic)
        {
            string description = (nic.Description ?? "") + " " + (nic.Name ?? "");
            return description.IndexOf("virtual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   description.IndexOf("vmware", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   description.IndexOf("hyper-v", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   description.IndexOf("loopback", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string Format(NetworkInterface nic)
        {
            try
            {
                byte[] bytes = nic.GetPhysicalAddress().GetAddressBytes();
                if (bytes == null || bytes.Length != 6 || bytes.All(b => b == 0)) return null;
                return string.Join("-", bytes.Select(b => b.ToString("X2")).ToArray());
            }
            catch { return null; }
        }
    }
}
