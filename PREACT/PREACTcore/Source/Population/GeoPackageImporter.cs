using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace PREACTCore.Population
{
    public sealed class GeoBoundingBox
    {
        public double MinLon { get; set; }
        public double MinLat { get; set; }
        public double MaxLon { get; set; }
        public double MaxLat { get; set; }

        public GeoBoundingBox(double minLon, double minLat, double maxLon, double maxLat)
        {
            MinLon = minLon;
            MinLat = minLat;
            MaxLon = maxLon;
            MaxLat = maxLat;
        }
    }

    public static class GeoPackageImporter
    {
        public static List<SynthesizedHousehold> Import(string gpkgPath, GeoBoundingBox clipExtent = null)
        {
            if (!File.Exists(gpkgPath))
                throw new FileNotFoundException("GeoPackage file not found: " + gpkgPath);

            List<SynthesizedHousehold> households = new List<SynthesizedHousehold>();
            Dictionary<string, SynthesizedHousehold> householdMap = new Dictionary<string, SynthesizedHousehold>(StringComparer.Ordinal);

            using (SqliteConnection conn = new SqliteConnection("Data Source=" + gpkgPath + ";Mode=ReadOnly"))
            {
                conn.Open();

                ValidateMetadata(conn);

                string sql = clipExtent == null
                    ? @"SELECT household_id, category, geom, veh_lon, veh_lat,
                               vehicles_available, evac_mode
                        FROM households;"
                    : @"SELECT h.household_id, h.category, h.geom, h.veh_lon, h.veh_lat,
                               h.vehicles_available, h.evac_mode
                        FROM households h
                        INNER JOIN rtree_households_geom idx ON h.fid = idx.id
                        WHERE idx.maxx >= @minX AND idx.minx <= @maxX
                          AND idx.maxy >= @minY AND idx.miny <= @maxY;";

                using (SqliteCommand cmd = conn.CreateCommand())
                {
                    cmd.CommandText = sql;
                    if (clipExtent != null)
                    {
                        cmd.Parameters.AddWithValue("@minX", clipExtent.MinLon);
                        cmd.Parameters.AddWithValue("@maxX", clipExtent.MaxLon);
                        cmd.Parameters.AddWithValue("@minY", clipExtent.MinLat);
                        cmd.Parameters.AddWithValue("@maxY", clipExtent.MaxLat);
                    }

                    using (SqliteDataReader reader = cmd.ExecuteReader())
                    {
                        int ordId = reader.GetOrdinal("household_id");
                        int ordCat = reader.GetOrdinal("category");
                        int ordGeom = reader.GetOrdinal("geom");
                        int ordVehLon = reader.GetOrdinal("veh_lon");
                        int ordVehLat = reader.GetOrdinal("veh_lat");
                        int ordVehAvail = reader.GetOrdinal("vehicles_available");
                        int ordEvacMode = reader.GetOrdinal("evac_mode");

                        while (reader.Read())
                        {
                            string hhId = reader.GetString(ordId);
                            byte[] geomBlob = (byte[])reader.GetValue(ordGeom);

                            double hhLon;
                            double hhLat;
                            DecodeGpkgPoint(geomBlob, out hhLon, out hhLat);

                            double? vehLon = reader.IsDBNull(ordVehLon) ? (double?)null : reader.GetDouble(ordVehLon);
                            double? vehLat = reader.IsDBNull(ordVehLat) ? (double?)null : reader.GetDouble(ordVehLat);

                            SynthesizedHousehold hh = new SynthesizedHousehold
                            {
                                HouseholdId = hhId,
                                Category = ParseEnum<HouseholdCategory>(reader.GetString(ordCat), HouseholdCategory.SingleWithoutChildren),
                                HouseholdLon = hhLon,
                                HouseholdLat = hhLat,
                                VehicleLon = vehLon,
                                VehicleLat = vehLat,
                                VehiclesAvailable = reader.GetInt32(ordVehAvail),
                                EvacMode = ParseEnum<EvacuationMode>(reader.GetString(ordEvacMode), EvacuationMode.SelfDrive),
                                Members = new List<PersonAgent>()
                            };

                            households.Add(hh);
                            householdMap[hhId] = hh;
                        }
                    }
                }

                if (households.Count == 0)
                    return households;

                using (SqliteCommand personCmd = conn.CreateCommand())
                {
                    personCmd.CommandText = @"
                        SELECT household_id, person_index, is_adult_member, age, age_bracket,
                               has_drivers_license, is_employed, is_mobility_impaired, daytime_location
                        FROM persons
                        ORDER BY household_id, person_index;";

                    using (SqliteDataReader reader = personCmd.ExecuteReader())
                    {
                        int ordHhId = reader.GetOrdinal("household_id");
                        int ordIdx = reader.GetOrdinal("person_index");
                        int ordAdult = reader.GetOrdinal("is_adult_member");
                        int ordAge = reader.GetOrdinal("age");
                        int ordBracket = reader.GetOrdinal("age_bracket");
                        int ordLic = reader.GetOrdinal("has_drivers_license");
                        int ordEmp = reader.GetOrdinal("is_employed");
                        int ordImp = reader.GetOrdinal("is_mobility_impaired");
                        int ordLoc = reader.GetOrdinal("daytime_location");

                        while (reader.Read())
                        {
                            string hhId = reader.GetString(ordHhId);
                            SynthesizedHousehold hh;
                            if (!householdMap.TryGetValue(hhId, out hh))
                                continue;

                            PersonAgent person = new PersonAgent
                            {
                                PersonIndex = reader.GetInt32(ordIdx),
                                IsAdultMember = reader.GetInt32(ordAdult) != 0,
                                Age = reader.GetInt32(ordAge),
                                Bracket = ParseEnum<AgeBracket>(reader.GetString(ordBracket), AgeBracket.Adult35To64),
                                HasDriversLicense = reader.GetInt32(ordLic) != 0,
                                IsEmployed = reader.GetInt32(ordEmp) != 0,
                                IsMobilityImpaired = reader.GetInt32(ordImp) != 0,
                                DaytimeLocation = ParseEnum<DaytimeLocationType>(reader.GetString(ordLoc), DaytimeLocationType.Home)
                            };

                            hh.Members.Add(person);
                        }
                    }
                }
            }

            return households;
        }

        private static void ValidateMetadata(SqliteConnection conn)
        {
            using (SqliteCommand checkCmd = conn.CreateCommand())
            {
                checkCmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name='preact_metadata';";
                if (checkCmd.ExecuteScalar() == null)
                    return;
            }

            using (SqliteCommand verCmd = conn.CreateCommand())
            {
                verCmd.CommandText = "SELECT value FROM preact_metadata WHERE key = 'schema_version';";
                object rawVer = verCmd.ExecuteScalar();
                if (rawVer != null)
                {
                    string ver = rawVer.ToString();
                    if (!ver.StartsWith("2.", StringComparison.Ordinal))
                        throw new InvalidDataException("Incompatible PREACT GeoPackage schema_version: " + ver);
                }
            }
        }

        private static void DecodeGpkgPoint(byte[] blob, out double x, out double y)
        {
            if (blob == null || blob.Length < 29 || blob[0] != 0x47 || blob[1] != 0x50)
                throw new InvalidDataException("Invalid OGC GeoPackage geometry binary header.");

            byte flags = blob[3];
            int envelopeIndicator = (flags >> 1) & 0x07;
            int envelopeBytes;
            switch (envelopeIndicator)
            {
                case 0: envelopeBytes = 0; break;
                case 1: envelopeBytes = 32; break;
                case 2: envelopeBytes = 48; break;
                case 3: envelopeBytes = 48; break;
                case 4: envelopeBytes = 64; break;
                default: throw new InvalidDataException("Unsupported GeoPackage envelope indicator.");
            }

            int wkbOffset = 8 + envelopeBytes;
            bool isLittleEndian = blob[wkbOffset] == 1;

            int coordOffset = wkbOffset + 5;
            ReadOnlySpan<byte> span = blob.AsSpan(coordOffset, 16);

            long xBits = isLittleEndian
                ? BinaryPrimitives.ReadInt64LittleEndian(span.Slice(0, 8))
                : BinaryPrimitives.ReadInt64BigEndian(span.Slice(0, 8));

            long yBits = isLittleEndian
                ? BinaryPrimitives.ReadInt64LittleEndian(span.Slice(8, 8))
                : BinaryPrimitives.ReadInt64BigEndian(span.Slice(8, 8));

            x = BitConverter.Int64BitsToDouble(xBits);
            y = BitConverter.Int64BitsToDouble(yBits);
        }

        private static TEnum ParseEnum<TEnum>(string raw, TEnum fallback) where TEnum : struct
        {
            TEnum parsed;
            return Enum.TryParse<TEnum>(raw, true, out parsed) ? parsed : fallback;
        }
    }
}
