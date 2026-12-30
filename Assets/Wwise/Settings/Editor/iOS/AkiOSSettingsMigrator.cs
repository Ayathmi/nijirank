/*******************************************************************************
The content of this file includes portions of the proprietary AUDIOKINETIC Wwise
Technology released in source code form as part of the game integration package.
The content of this file may not be used without valid licenses to the
AUDIOKINETIC Wwise Technology.
Note that the use of the game engine is subject to the Unity(R) Terms of
Service at https://unity3d.com/legal/terms-of-service

License Usage

Licensees holding valid licenses to the AUDIOKINETIC Wwise Technology may use
this file in accordance with the end user license agreement provided with the
software or, alternatively, in accordance with the terms contained
in a written agreement between you and Audiokinetic Inc.
Copyright (c) 2026 Audiokinetic Inc.
*******************************************************************************/

using System;
using System.Collections.Generic;
using Wwise.SDK;

namespace AK.Wwise.Unity.Settings.Editor
{
#pragma warning disable CS0618 // Type or member is obsolete, we need to access for migration
	internal class AkiOSSettingsMigrator : IPlatformMigrator
	{
		public string SettingsName => "iOS";
		public string PlatformId => "iOS";

		public List<AkOptionNamespace> Migrate(AkCommonAdvancedSettings advancedSettings, List<AkOptionNamespace> advancedOverrides,
			List<AkOptionNamespace> sdkDefaults)
		{
			var iosSettings = (AkiOSSettings.PlatformAdvancedSettings)advancedSettings;
			var resultNamespaces = new List<AkOptionNamespace>();

			AkOptionExtensions.AppendOptionOverride(sdkDefaults, resultNamespaces, "iOS", "AudioSession_Category", (long)iosSettings.m_AudioSessionCategory);

			// AudioSession CategoryOptions (Flags -> individual bools)
			var co = iosSettings.m_AudioSessionCategoryOptions;
			AkOptionExtensions.AppendOptionOverride(sdkDefaults, resultNamespaces, "iOS", "AudioSession_MixWithOthers", (co & AkiOSSettings.PlatformAdvancedSettings.CategoryOptions.MixWithOthers) != 0);
			AkOptionExtensions.AppendOptionOverride(sdkDefaults, resultNamespaces, "iOS", "AudioSession_DuckOthers", (co & AkiOSSettings.PlatformAdvancedSettings.CategoryOptions.DuckOthers) != 0);
			AkOptionExtensions.AppendOptionOverride(sdkDefaults, resultNamespaces, "iOS", "AudioSession_AllowBluetooth", (co & AkiOSSettings.PlatformAdvancedSettings.CategoryOptions.AllowBluetooth) != 0);
			AkOptionExtensions.AppendOptionOverride(sdkDefaults, resultNamespaces, "iOS", "AudioSession_DefaultToSpeaker", (co & AkiOSSettings.PlatformAdvancedSettings.CategoryOptions.DefaultToSpeaker) != 0);
			AkOptionExtensions.AppendOptionOverride(sdkDefaults, resultNamespaces, "iOS", "AudioSession_AllowBluetoothA2DP", (co & AkiOSSettings.PlatformAdvancedSettings.CategoryOptions.AllowBluetoothA2DP) != 0);

			AkOptionExtensions.AppendOptionOverride(sdkDefaults, resultNamespaces, "iOS", "AudioSession_Mode", (long)iosSettings.m_AudioSessionMode);

			AkOptionExtensions.AppendOptionOverride(sdkDefaults, resultNamespaces, "iOS", "AudioSession_RouteSharingPolicy", (long)iosSettings.m_AudioSessionRouteSharingPolicy);

			AkOptionExtensions.AppendOptionOverride(sdkDefaults, resultNamespaces, "Output", "MaxSystemAudioObjects", iosSettings.NumSpatialAudioPointSources);

			AkOptionExtensions.AppendOptionOverride(sdkDefaults, resultNamespaces, "Output", "EnableVerboseSystemLog", iosSettings.VerboseSystemOutput);

			return resultNamespaces;
		}
	}
#pragma warning restore CS0618 // Type or member is obsolete
}
