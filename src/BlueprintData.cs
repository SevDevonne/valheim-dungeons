using System;
using System.Collections.Generic;
using UnityEngine;

namespace ValeriusYADM
{
    using global::System.IO;

    // Infinity Hammer stores typed ZDO values in its extended blueprint field.
    internal sealed class BlueprintData
    {
        private readonly List<KeyValuePair<int, object>> _fields = new List<KeyValuePair<int, object>>();

        internal bool HasFields => _fields.Count > 0;

        internal static BlueprintData Read(string encoded)
        {
            var data = new BlueprintData();
            if (string.IsNullOrWhiteSpace(encoded))
            {
                return data;
            }

            using (var stream = new MemoryStream(Convert.FromBase64String(encoded)))
            using (var reader = new BinaryReader(stream))
            {
                int flags = reader.ReadInt32();
                if ((flags & ~0xDF) != 0)
                {

                    throw new System.FormatException(string.Format("Unsupported blueprint ZDO flags: {0}", flags));
                }

                void Group(int flag, Func<object> read)
                {
                    if ((flags & flag) == 0)
                    {
                        return;
                    }

                    int count = reader.ReadByte();
                    for (int i = 0; i < count; i++)
                    {
                        int hash = reader.ReadInt32();
                        data._fields.Add(new KeyValuePair<int, object>(hash, read()));
                    }
                }
                Group(1, () => reader.ReadSingle());
                Group(2, () => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
                Group(4, () => new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
                Group(8, () => reader.ReadInt32());
                Group(64, () => reader.ReadInt64());
                Group(16, () => reader.ReadString());
                Group(128, () =>
                {
                    int length = reader.ReadInt32();
                    if (length < 0 || length > stream.Length - stream.Position)
                    {

                        throw new System.FormatException("Invalid blueprint byte array length");
                    }

                    return reader.ReadBytes(length);
                });
                if (stream.Position != stream.Length)
                {

                    throw new System.FormatException("Unexpected trailing blueprint ZDO data");
                }
            }
            return data;
        }

        internal void Apply(ZDO zdo)
        {
            foreach (var field in _fields)
            {
                int key = field.Key;
                switch (field.Value)
                {
                    case float f:
                        zdo.Set(key, f);
                        break;
                    case Vector3 v:
                        zdo.Set(key, v);
                        break;
                    case Quaternion q:
                        zdo.Set(key, q);
                        break;
                    case int i:
                        zdo.Set(key, i);
                        break;
                    case long l:
                        zdo.Set(key, l);
                        break;
                    case string s:
                        zdo.Set(key, s);
                        break;
                    case byte[] b:
                        zdo.Set(key, b);
                        break;
                }
            }
        }
    }
}

