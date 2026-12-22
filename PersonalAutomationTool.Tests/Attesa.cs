using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace PersonalAutomationTool.Tests
{
    /// <summary>Attese dei test su eventi del file system e lavori in background: finché una condizione è vera, non a tempo fisso.</summary>
    internal static class Attesa
    {
        public static readonly TimeSpan Massima = TimeSpan.FromSeconds(15);

        public static async Task<bool> FinoA(Func<bool> condizione)
        {
            var cronometro = Stopwatch.StartNew();
            while (cronometro.Elapsed < Massima)
            {
                if (condizione()) return true;
                await Task.Delay(20);
            }
            return condizione();
        }
    }
}
