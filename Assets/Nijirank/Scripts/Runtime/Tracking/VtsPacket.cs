using System;
using System.Text;
using System.Text.Json;
using UnityEngine;

namespace Nijirank.Tracking
{
    // Fields follow DenchiSoft/VTubeStudioBlendshapeUDPReceiverTest. Read UTF-8
    // in-place and map each k/v by name, regardless of its order in the packet.
    internal static class VtsPacket
    {
        static readonly byte[][] Names = Array.ConvertAll(Enum.GetNames(typeof(FaceChannel)), Encoding.UTF8.GetBytes);

        public static bool TryRead(ReadOnlySpan<byte> data, FaceFrame sample)
        {
            sample.Clear();
            var reader = new Utf8JsonReader(data);
            bool hasFaceFlag = false;
            try
            {
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals("Timestamp"))
                    {
                        if (!reader.Read() || reader.TokenType != JsonTokenType.Number ||
                            !reader.TryGetInt64(out long timestamp) || timestamp < 0) return false;
                        sample.TimestampMilliseconds = timestamp;
                    }
                    else if (reader.ValueTextEquals("Hotkey"))
                    {
                        if (!reader.Read() || reader.TokenType != JsonTokenType.Number ||
                            !reader.TryGetInt32(out int hotkey)) return false;
                        sample.Hotkey = hotkey;
                    }
                    else if (reader.ValueTextEquals("FaceFound"))
                    {
                        if (!reader.Read() || (reader.TokenType != JsonTokenType.True &&
                            reader.TokenType != JsonTokenType.False)) return false;
                        sample.Tracked = reader.GetBoolean();
                        hasFaceFlag = true;
                    }
                    else if (reader.ValueTextEquals("Position")) sample.Position = ReadVector(ref reader);
                    else if (reader.ValueTextEquals("Rotation")) sample.RotationDegrees = ReadVector(ref reader);
                    else if (reader.ValueTextEquals("EyeLeft")) sample.EyeLeft = ReadVector(ref reader);
                    else if (reader.ValueTextEquals("EyeRight")) sample.EyeRight = ReadVector(ref reader);
                    else if (reader.ValueTextEquals("BlendShapes")) ReadChannels(ref reader, sample);
                    else reader.Skip();
                }
                if (!hasFaceFlag || reader.TokenType != JsonTokenType.EndObject || reader.Read()) return false;
            }
            catch (JsonException) { return false; }

            var r = sample.RotationDegrees;
            sample.Rotation = Quaternion.Euler(-r.y, -r.x, r.z);
            return true;
        }

        static float ReadNumber(ref Utf8JsonReader reader)
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetSingle(out float value) ||
                float.IsInfinity(value) || float.IsNaN(value)) throw new JsonException();
            return value;
        }

        static Vector3 ReadVector(ref Utf8JsonReader reader)
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new JsonException();
            Vector3 vector = default;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("x")) vector.x = ReadNumber(ref reader);
                else if (reader.ValueTextEquals("y")) vector.y = ReadNumber(ref reader);
                else if (reader.ValueTextEquals("z")) vector.z = ReadNumber(ref reader);
                else reader.Skip();
            }
            return vector;
        }

        static void ReadChannels(ref Utf8JsonReader reader, FaceFrame sample)
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray) throw new JsonException();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException();
                int channel = -1;
                float? value = null;
                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals("k"))
                    {
                        if (!reader.Read() || reader.TokenType != JsonTokenType.String) throw new JsonException();
                        channel = FindChannel(reader.ValueSpan);
                    }
                    else if (reader.ValueTextEquals("v")) value = ReadNumber(ref reader);
                    else reader.Skip();
                }
                if (channel >= 0 && value.HasValue) sample[(FaceChannel)channel] = value.Value;
            }
        }

        static int FindChannel(ReadOnlySpan<byte> key)
        {
            // VTS names use PascalCase, ARKit names use lower camel case.
            for (int i = 0; i < Names.Length; i++)
            {
                var name = Names[i];
                if (key.Length == name.Length && (key[0] | 0x20) == (name[0] | 0x20) &&
                    key.Slice(1).SequenceEqual(name.AsSpan(1))) return i;
            }
            return -1;
        }
    }
}
