using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Reflection;
using System.Threading;
using System.Xml.Serialization;
using Microsoft.Extensions.Logging;
using Translumo.Utils.Extensions;

namespace Translumo.Configuration
{
    public class  ConfigurationStorage
    {
        private const int SAVE_DELAY_MS = 700;

        private readonly IServiceProvider _serviceProvider;
        private readonly IList<Type> _configurationTypes;
        private readonly ILogger _logger;
        private readonly object _saveLock = new object();
        private readonly Timer _saveTimer;

        public ConfigurationStorage(IServiceProvider serviceProvider, ILogger<ConfigurationStorage> logger)
        {
            this._logger = logger;
            _serviceProvider = serviceProvider;
            _configurationTypes = new List<Type>();
            _saveTimer = new Timer(_ => SaveConfiguration(), null, Timeout.Infinite, Timeout.Infinite);
        }

        public void RegisterConfiguration<TConfiguration>()
            where TConfiguration: class
        {
            if (!_configurationTypes.Contains(typeof(TConfiguration)))
            {
                _configurationTypes.Add(typeof(TConfiguration));
            }
        }

        public void LoadConfiguration()
        {
            List<object> configurations = _configurationTypes.Select(type => _serviceProvider.GetService(type)).ToList();
            var serializer = new XmlSerializer(typeof(List<object>), _configurationTypes.ToArray());
            List<object> savedConfigs;
            try
            {
                var confPath = GetConfigurationPath();
                _logger.LogTrace($"Loading configuration from '{confPath}'");
                var encryptedConfiguration = File.ReadAllBytes(confPath);
                var configurationBytes = ProtectedData.Unprotect(encryptedConfiguration, null, DataProtectionScope.CurrentUser);
                try
                {
                    var xml = DropRemovedEngines(Encoding.UTF8.GetString(configurationBytes).TrimStart('\uFEFF'));
                    using var reader = new StringReader(xml);
                    savedConfigs = (List<object>)serializer.Deserialize(reader);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(configurationBytes);
                }

                foreach (var configuration in configurations)
                {
                    var savedConfig = savedConfigs.FirstOrDefault(dc => dc.GetType() == configuration.GetType());
                    if (savedConfig == null)
                    {
                        continue;
                    }

                    savedConfig.MapTo(configuration);
                }
                _logger.LogTrace("Configuration loaded");
            }
            catch (FileNotFoundException)
            {
                //IGNORE
            }
            catch (Exception)
            {
                _logger.LogError($"Unexpected error loading configuration");
            }

            SubscribeToChanges(configurations);
        }


        private void SubscribeToChanges(IEnumerable<object> configurations)
        {
            foreach (var configuration in configurations)
            {
                Subscribe(configuration);
                foreach (var property in configuration.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (property.CanRead && property.GetIndexParameters().Length == 0)
                    {
                        Subscribe(property.GetValue(configuration));
                    }
                }
            }
        }

        private void Subscribe(object target)
        {
            if (target is INotifyPropertyChanged notifyingTarget)
            {
                notifyingTarget.PropertyChanged -= ConfigurationOnPropertyChanged;
                notifyingTarget.PropertyChanged += ConfigurationOnPropertyChanged;
            }
        }

        private void ConfigurationOnPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            _saveTimer.Change(SAVE_DELAY_MS, Timeout.Infinite);
        }

        public void SaveConfiguration()
        {
            lock (_saveLock)
            {
                List<object> configurations = _configurationTypes.Select(type => _serviceProvider.GetService(type)).ToList();

                var serializer = new XmlSerializer(typeof(List<object>), _configurationTypes.ToArray());
                var savePath = GetConfigurationPath();
                _logger.LogTrace($"Saving configuration to '{savePath}'");
                try
                {
                    using var buffer = new MemoryStream();
                    serializer.Serialize(buffer, configurations);
                    var configurationBytes = buffer.ToArray();
                    byte[] encryptedConfiguration;
                    try
                    {
                        encryptedConfiguration = ProtectedData.Protect(configurationBytes, null, DataProtectionScope.CurrentUser);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(configurationBytes);
                    }
                    var pendingPath = savePath + ".tmp";
                    File.WriteAllBytes(pendingPath, encryptedConfiguration);
                    File.Move(pendingPath, savePath, overwrite: true);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"Failed to save configuration to '{savePath}'");
                }
            }
        }


        private static string DropRemovedEngines(string configuration)
        {
            configuration = configuration.Replace("<Translator>Papago</Translator>", "<Translator>Google</Translator>");

            return Regex.Replace(configuration, @"\s*<OcrConfiguration xsi:type=""TesseractOCRConfiguration"">.*?</OcrConfiguration>", string.Empty, RegexOptions.Singleline);
        }

        private string GetConfigurationPath()
        {
            const string CONFIGURATION_FILE = "settings.windows";

            // Portable settings keep this trial independent of the installed Translumo version.
            string appDirectory = Path.Combine(AppContext.BaseDirectory, "Settings");
            if (!Directory.Exists(appDirectory))
            {
                Directory.CreateDirectory(appDirectory);
            }

            return Path.Combine(appDirectory, CONFIGURATION_FILE);
        }
    }
}
