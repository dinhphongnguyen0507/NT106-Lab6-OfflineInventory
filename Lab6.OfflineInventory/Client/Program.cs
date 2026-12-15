using Client.Data;
using Client.Form;

namespace Client
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            string? dataDirectory = ResolveDataDirectory(args);
            ApplicationConfiguration.Initialize();
            Application.Run(new FrmMain(dataDirectory));
        }

        private static string? ResolveDataDirectory(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "--data-dir", StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }

                if (string.Equals(args[i], "--profile", StringComparison.OrdinalIgnoreCase))
                {
                    return Path.Combine(LocalDatabase.GetDefaultDataDirectory(), $"profile_{args[i + 1]}");
                }
            }

            return null;
        }
    }
}
