using System.IO;
using BepInEx;
using BepInEx.Configuration;

namespace SPEAR.Game
{
    internal sealed class PillarSettings
    {
        private readonly ConfigFile _host;
        private readonly string _pillar;
        private readonly ConfigFile? _legacy;

        internal PillarSettings(ConfigFile host, string pillar, string standaloneId)
        {
            _host = host;
            _pillar = pillar;
            string path = Path.Combine(Paths.ConfigPath, standaloneId + ".cfg");
            if (File.Exists(path))
                _legacy = new ConfigFile(path, saveOnInit: false) { SaveOnConfigSet = false };
        }

        internal ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string description)
        {
            T initialValue = _legacy == null ? defaultValue : _legacy.Bind(section, key, defaultValue).Value;
            return _host.Bind(_pillar + "." + section, key, initialValue, description);
        }
    }
}
