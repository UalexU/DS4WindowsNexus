namespace Nexus.Viiper;

public static class ServerLaunch
{
    // Alia5's Windows GUI-launch init checks os.Args[1] before CLI parsing.
    // A leading option invokes its interactive wizard even when 'server' follows.
    // VIIPER v0.10.1 renamed require-local-host-auth to require-localhost-auth (Alia5/VIIPER 0ad11f6).
    public static string[] Arguments(string configPath, int apiPort, int usbPort, bool autoAttach = true) =>
    [
        "server", "--config=" + configPath, "--update-notify=none", "--log.level=error", "--no-tray",
        "--api.addr=127.0.0.1:" + apiPort, "--usb.addr=127.0.0.1:" + usbPort,
        "--api.require-localhost-auth=true", "--api.auto-attach-local-client=" + (autoAttach ? "true" : "false")
    ];
}
