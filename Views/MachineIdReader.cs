using Microsoft.Win32;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Идентификаторът на компютъра за лиценза: от MachineGuid на Windows, хеширан (номерът не се изпраща).</summary>
public static class MachineIdReader
{
    public static string Get()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            if (k?.GetValue("MachineGuid") is string g && g.Length > 0) return Activation.MachineFrom(g);
        }
        catch (Exception) { }
        return Activation.MachineFrom(Environment.MachineName + "|" + Environment.UserName);
    }
}
