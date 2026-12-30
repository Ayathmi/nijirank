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
using UnityEngine;
[System.Obsolete(AkUnitySoundEngine.Migrated_Setting_AkOption_2026_1_2)]
public class AkiOSSettings : AkWwiseInitializationSettings.PlatformSettings
{
	[System.Obsolete(AkUnitySoundEngine.Migrated_Setting_AkOption_2026_1_2)]
	public override AkCommonUserSettings GetUserSettings()
	{
		return UserSettings;
	}

	[System.Obsolete(AkUnitySoundEngine.Migrated_Setting_AkOption_2026_1_2)]
	public override AkCommonAdvancedSettings GetAdvancedSettings()
	{
		return AdvancedSettings;
	}

	[System.Obsolete(AkUnitySoundEngine.Migrated_Setting_AkOption_2026_1_2)]
	public override AkCommonCommSettings GetCommsSettings()
	{
		return CommsSettings;
	}

	[System.Serializable]
	public class PlatformAdvancedSettings : AkCommonAdvancedSettings
	{
		public enum Category
		{
			Ambient,
			SoloAmbient,
			PlayAndRecord,
			Playback
		}

		[System.Obsolete(AkUnitySoundEngine.Migrated_Setting_AkOption_2026_1_2)]
		public Category m_AudioSessionCategory = Category.SoloAmbient;

		[Flags]
		public enum CategoryOptions
		{
			MixWithOthers = 1,
			DuckOthers = 2,
			AllowBluetooth = 4,
			DefaultToSpeaker = 8,
			AllowBluetoothA2DP = 0x20
		}

		[AkEnumFlag(typeof(CategoryOptions))]
		[System.Obsolete(AkUnitySoundEngine.Migrated_Setting_AkOption_2026_1_2)]
		public CategoryOptions m_AudioSessionCategoryOptions = CategoryOptions.DuckOthers;

		public enum Mode
		{
			Default,
			VoiceChat,
			GameChat,
			VideoRecording,
			Measurement,
			MoviePlayback,
			VideoChat,
		}

		[System.Obsolete(AkUnitySoundEngine.Migrated_Setting_AkOption_2026_1_2)]
		public Mode m_AudioSessionMode = Mode.Default;
		
		public enum RouteSharingPolicy
		{
			Default = 0,
			LongFormAudio = 1,
			LongFormVideo = 3,
		}

		[System.Obsolete(AkUnitySoundEngine.Migrated_Setting_AkOption_2026_1_2)]
		public RouteSharingPolicy m_AudioSessionRouteSharingPolicy = RouteSharingPolicy.Default;
		
		[System.Obsolete(AkUnitySoundEngine.Migrated_Setting_AkOption_2026_1_2)]
		public uint NumSpatialAudioPointSources = 128;
		
		[System.Obsolete(AkUnitySoundEngine.Migrated_Setting_AkOption_2026_1_2)]
		public bool VerboseSystemOutput = false;
	}

	[SerializeField]
	private AkCommonUserSettings UserSettings;

	[SerializeField]
	private PlatformAdvancedSettings AdvancedSettings;

	[SerializeField]
	private AkCommonCommSettings CommsSettings;
}

