using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PREACT.Utility.Math;

namespace PREACTCore.Population
{
    public enum HouseholdCategory
    {
        SingleWithoutChildren,
        SingleWithChildren0To24,
        SingleWithChildren25Plus,
        CoupleWithoutChildren,
        CoupleWithChildren0To24,
        CoupleWithChildren25Plus,
        OthersWithoutChildren,
        OthersWithChildren0To24,
        OthersWithChildren25Plus
    }

    public enum AgeBracket
    {
        Child0To5,
        Child6To17,
        YoungAdult18To24,
        Adult25To34,
        Adult35To64,
        Senior65To79,
        Senior80Plus
    }

    public enum DaytimeLocationType
    {
        Home,
        HomeWorkFromHome,
        Workplace,
        School,
        Preschool
    }

    public enum EvacuationMode
    {
        SelfDrive,
        SplitVehicle,
        TransitOrWalk,
        AssistedParatransit
    }

    public sealed class PersonAgent
    {
        public int PersonIndex { get; set; }
        public bool IsAdultMember { get; set; }
        public int Age { get; set; }
        public AgeBracket Bracket { get; set; }
        public bool HasDriversLicense { get; set; }
        public bool IsEmployed { get; set; }
        public bool IsMobilityImpaired { get; set; }
        public DaytimeLocationType DaytimeLocation { get; set; }
    }

    public sealed class SynthesizedHousehold
    {
        public string HouseholdId { get; set; } = string.Empty;
        public HouseholdCategory Category { get; set; }
        public double HouseholdLon { get; set; }
        public double HouseholdLat { get; set; }
        public double? VehicleLon { get; set; }
        public double? VehicleLat { get; set; }

        public List<PersonAgent> Members { get; set; } = new List<PersonAgent>();
        public int TotalPersons => Members.Count;
        public int LicensedDrivers => Members.Count(m => m.HasDriversLicense);
        public int EmployedCount => Members.Count(m => m.IsEmployed);
        public int ChildCount => Members.Count(m => !m.IsAdultMember);
        public bool HasMobilityImpaired => Members.Any(m => m.IsMobilityImpaired);

        public int VehiclesAvailable { get; set; }
        public int EffectiveVehicles => Math.Min(VehiclesAvailable, LicensedDrivers);
        public EvacuationMode EvacMode { get; set; }
    }

    /// <summary>
    /// Holds all the data/statistical distributions that has been user speicified in csv
    /// </summary>
    public sealed class HouseholdTypeSpec
    {
        public HouseholdCategory Category { get; set; }
        public string RawName { get; set; } = string.Empty;
        public double HouseholdProbability { get; set; }
        public double AvgAdults { get; set; }

        public double[] ChildProbabilities { get; set; } = new double[4]; // 0, 1, 2, 3+
        public double AvgKidsIn3Plus { get; set; }
        public double[] ChildAgeProbabilities { get; set; } = new double[4]; // 0-5, 6-17, 18-24, 25+

        public double[] AdultAgeProbabilities { get; set; } = new double[5]; // 18-24, 25-34, 35-64, 65-79, 80+
        public double[] VehicleCountProbabilities { get; set; } = new double[4]; // 0, 1, 2, 3+
        public double AvgVehiclesIn3Plus { get; set; }

        public double[] LicenseRates { get; set; } = new double[5]; // 18-24, 25-34, 35-64, 65-79, 80+
        public double[] ImpairedRates { get; set; } = new double[3]; // 18-64, 65-79, 80+
        public double[] EmploymentRates { get; set; } = new double[5]; // 18-24, 25-34, 35-64, 65-79, 80+

        public double WorkFromHomeRate { get; set; }
        public double PreschoolEnroll0To5 { get; set; }

        public CDFSampler<int> KidCountSampler { get; set; }
        public CDFSampler<AgeBracket> KidAgeSampler { get; set; }
        public CDFSampler<AgeBracket> AdultAgeSampler { get; set; }
        public CDFSampler<int> VehicleCountSampler { get; set; }

        public double ExpectedVehiclesPerHousehold =>
            VehicleCountProbabilities[1] * 1.0 + VehicleCountProbabilities[2] * 2.0 + VehicleCountProbabilities[3] * 3.2;
    }

    public sealed class DemographicProfile
    {
        private readonly Dictionary<HouseholdCategory, HouseholdTypeSpec> _specs;
        private readonly CDFSampler<HouseholdCategory> _categorySampler;

        private static readonly AgeBracket[] AdultBrackets = new AgeBracket[]
        {
            AgeBracket.YoungAdult18To24,
            AgeBracket.Adult25To34,
            AgeBracket.Adult35To64,
            AgeBracket.Senior65To79,
            AgeBracket.Senior80Plus
        };

        private static readonly AgeBracket[] KidBrackets = new AgeBracket[]
        {
            AgeBracket.Child0To5,
            AgeBracket.Child6To17,
            AgeBracket.YoungAdult18To24,
            AgeBracket.Adult25To34
        };

        public DemographicProfile(IEnumerable<HouseholdTypeSpec> specs)
        {
            List<HouseholdTypeSpec> list = specs.ToList();
            if (list.Count == 0)
                throw new ArgumentException("Demographic profile cannot be empty.");

            _specs = list.ToDictionary(s => s.Category);

            double[] probs = list.Select(s => s.HouseholdProbability).ToArray();
            HouseholdCategory[] cats = list.Select(s => s.Category).ToArray();
            _categorySampler = new CDFSampler<HouseholdCategory>(probs, cats);

            foreach (HouseholdTypeSpec spec in list)
            {
                if (spec.ChildProbabilities.Sum() > 0)
                    spec.KidCountSampler = new CDFSampler<int>((double[])spec.ChildProbabilities.Clone(), new int[] { 0, 1, 2, 3 });

                if (spec.ChildAgeProbabilities.Sum() > 0)
                    spec.KidAgeSampler = new CDFSampler<AgeBracket>((double[])spec.ChildAgeProbabilities.Clone(), KidBrackets);

                if (spec.AdultAgeProbabilities.Sum() > 0)
                    spec.AdultAgeSampler = new CDFSampler<AgeBracket>((double[])spec.AdultAgeProbabilities.Clone(), AdultBrackets);

                if (spec.VehicleCountProbabilities.Sum() > 0)
                    spec.VehicleCountSampler = new CDFSampler<int>((double[])spec.VehicleCountProbabilities.Clone(), new int[] { 0, 1, 2, 3 });
            }
        }

        public static DemographicProfile LoadFromCsv(string csvPath)
        {
            if (!File.Exists(csvPath))
                throw new FileNotFoundException("Demographic profile CSV not found: " + csvPath);

            using (StreamReader reader = new StreamReader(csvPath))
            {
                string headerLine = reader.ReadLine();
                if (string.IsNullOrWhiteSpace(headerLine))
                    throw new InvalidDataException("CSV file is empty.");

                string[] headers = headerLine.Split(',').Select(h => h.Trim()).ToArray();
                Dictionary<string, int> colIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < headers.Length; i++)
                    colIndex[headers[i]] = i;

                List<HouseholdTypeSpec> specs = new List<HouseholdTypeSpec>();
                int lineNum = 1;

                while (!reader.EndOfStream)
                {
                    string line = reader.ReadLine();
                    lineNum++;
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    string[] cells = line.Split(',');
                    string rawType = GetString(cells, colIndex, "household_type");
                    HouseholdCategory category = ParseCategory(rawType, lineNum);

                    HouseholdTypeSpec spec = new HouseholdTypeSpec
                    {
                        Category = category,
                        RawName = rawType,
                        HouseholdProbability = GetDouble(cells, colIndex, "household_probability"),
                        AvgAdults = GetDouble(cells, colIndex, "avg_adults", 1.0),

                        ChildProbabilities = new double[]
                        {
                            GetDouble(cells, colIndex, "kid_share_0"),
                            GetDouble(cells, colIndex, "kid_share_1"),
                            GetDouble(cells, colIndex, "kid_share_2"),
                            GetDouble(cells, colIndex, "kid_share_3p")
                        },
                        AvgKidsIn3Plus = GetDouble(cells, colIndex, "avg_kids_in_3p", 3.0),

                        ChildAgeProbabilities = new double[]
                        {
                            GetDouble(cells, colIndex, "kid_age_share_0_5"),
                            GetDouble(cells, colIndex, "kid_age_share_6_17"),
                            GetDouble(cells, colIndex, "kid_age_share_18_24"),
                            GetDouble(cells, colIndex, "kid_age_share_25p")
                        },

                        AdultAgeProbabilities = new double[]
                        {
                            GetDouble(cells, colIndex, "adult_age_share_18_24"),
                            GetDouble(cells, colIndex, "adult_age_share_25_34"),
                            GetDouble(cells, colIndex, "adult_age_share_35_64"),
                            GetDouble(cells, colIndex, "adult_age_share_65_79"),
                            GetDouble(cells, colIndex, "adult_age_share_80p")
                        },

                        VehicleCountProbabilities = new double[]
                        {
                            GetDouble(cells, colIndex, "veh_share_0"),
                            GetDouble(cells, colIndex, "veh_share_1"),
                            GetDouble(cells, colIndex, "veh_share_2"),
                            GetDouble(cells, colIndex, "veh_share_3p")
                        },
                        AvgVehiclesIn3Plus = GetDouble(cells, colIndex, "avg_vehicles_in_3p", 3.0),

                        LicenseRates = new double[]
                        {
                            GetDouble(cells, colIndex, "license_rate_18_24"),
                            GetDouble(cells, colIndex, "license_rate_25_34"),
                            GetDouble(cells, colIndex, "license_rate_35_64"),
                            GetDouble(cells, colIndex, "license_rate_65_79"),
                            GetDouble(cells, colIndex, "license_rate_80p")
                        },

                        ImpairedRates = new double[]
                        {
                            GetDouble(cells, colIndex, "impaired_rate_18_64"),
                            GetDouble(cells, colIndex, "impaired_rate_65_79"),
                            GetDouble(cells, colIndex, "impaired_rate_80p")
                        },

                        EmploymentRates = new double[]
                        {
                            GetDouble(cells, colIndex, "emp_rate_18_24"),
                            GetDouble(cells, colIndex, "emp_rate_25_34"),
                            GetDouble(cells, colIndex, "emp_rate_35_64"),
                            GetDouble(cells, colIndex, "emp_rate_65_79"),
                            GetDouble(cells, colIndex, "emp_rate_80p")
                        },

                        WorkFromHomeRate = GetDouble(cells, colIndex, "work_from_home_rate"),
                        PreschoolEnroll0To5 = GetDouble(cells, colIndex, "preschool_enroll_0_5")
                    };

                    specs.Add(spec);
                }

                return new DemographicProfile(specs);
            }
        }

        public SynthesizedHousehold SynthesizeHousehold(
            string householdId,
            double hhLon,
            double hhLat,
            double vehLon,
            double vehLat)
        {
            HouseholdCategory category = _categorySampler.DrawSample();
            HouseholdTypeSpec spec = _specs[category];

            List<PersonAgent> members = new List<PersonAgent>();
            int personIdx = 0;

            //Adult count (stochastic rounding handles fractional avg_adults e.g. 2.4)
            int baseAdults = (int)Math.Floor(spec.AvgAdults);
            double frac = spec.AvgAdults - baseAdults;
            int adultCount = baseAdults + (PREACT.Math.Random.valueD < frac ? 1 : 0);
            adultCount = Math.Max(1, adultCount);

            //Sample primary adult age; correlate partner 2 via Gaussian offset N(0, 4.5)
            int primaryAge = SampleAdultAge(spec);
            for (int a = 0; a < adultCount; a++)
            {
                int age;
                if (a == 0)
                {
                    age = primaryAge;
                }
                else if (a == 1)
                {
                    int partnerAge = (int)Math.Round(primaryAge + SampleGaussian(0.0, 4.5));
                    age = ClampInt(partnerAge, 18, 99);
                }
                else
                {
                    age = SampleAdultAge(spec);
                }

                members.Add(CreateAdultOrYoungAdultAgent(personIdx++, true, age, spec));
            }

            //Determine child count (disaggregating 3+ via geometric tail matching avg_kids_in_3p)
            int childCount = 0;
            if (spec.KidCountSampler != null)
            {
                int rawKids = spec.KidCountSampler.DrawSample();
                if (rawKids < 3)
                {
                    childCount = rawKids;
                }
                else
                {
                    double excessMean = Math.Max(0.0, spec.AvgKidsIn3Plus - 3.0);
                    int extra = 0;
                    if (excessMean > 0)
                    {
                        double pStop = 1.0 / (1.0 + excessMean);
                        while (PREACT.Math.Random.valueD > pStop && extra < 8)
                            extra++;
                    }
                    childCount = 3 + extra;
                }
            }

            //Sample each child's age bracket and build agent
            for (int k = 0; k < childCount; k++)
            {
                AgeBracket bracket = spec.KidAgeSampler != null
                    ? spec.KidAgeSampler.DrawSample()
                    : AgeBracket.Child6To17;

                if (bracket == AgeBracket.Child0To5)
                {
                    int age = (int)(PREACT.Math.Random.valueD * 6);
                    bool inPreschool = PREACT.Math.Random.valueD < spec.PreschoolEnroll0To5;
                    members.Add(new PersonAgent
                    {
                        PersonIndex = personIdx++,
                        IsAdultMember = false,
                        Age = age,
                        Bracket = AgeBracket.Child0To5,
                        DaytimeLocation = inPreschool ? DaytimeLocationType.Preschool : DaytimeLocationType.Home
                    });
                }
                else if (bracket == AgeBracket.Child6To17)
                {
                    int age = 6 + (int)(PREACT.Math.Random.valueD * 12);
                    members.Add(new PersonAgent
                    {
                        PersonIndex = personIdx++,
                        IsAdultMember = false,
                        Age = age,
                        Bracket = AgeBracket.Child6To17,
                        DaytimeLocation = DaytimeLocationType.School
                    });
                }
                else
                {
                    int age = bracket == AgeBracket.YoungAdult18To24
                        ? 18 + (int)(PREACT.Math.Random.valueD * 7)
                        : 25 + (int)(PREACT.Math.Random.valueD * 15);

                    members.Add(CreateAdultOrYoungAdultAgent(personIdx++, false, age, spec));
                }
            }

            EnforceChildcareSupervision(members);

            SynthesizedHousehold hh = new SynthesizedHousehold
            {
                HouseholdId = householdId,
                Category = category,
                HouseholdLon = hhLon,
                HouseholdLat = hhLat,
                Members = members
            };

            //Propensity-adjusted vehicle count
            int vehicles = SamplePropensityVehicles(hh, spec);
            AssignVehiclesAndEvacMode(hh, vehicles, vehLon, vehLat);

            //Determine child count (disaggregating 3+ via geometric tail matching avg_kids_in_3p)
            int vehicleCount = 0;
            if (spec.VehicleCountSampler != null)
            {
                int rawVehicles = spec.VehicleCountSampler.DrawSample();
                if (rawVehicles < 3)
                {
                    vehicleCount = rawVehicles;
                }
                else
                {
                    double excessMean = Math.Max(0.0, spec.AvgVehiclesIn3Plus - 3.0);
                    int extra = 0;
                    if (excessMean > 0)
                    {
                        double pStop = 1.0 / (1.0 + excessMean);
                        while (PREACT.Math.Random.valueD > pStop && extra < 8)
                            extra++;
                    }
                    vehicleCount = 3 + extra;
                }
            }

            return hh;
        }

        private static void EnforceChildcareSupervision(List<PersonAgent> members)
        {
            bool hasUnenrolledToddlerAtHome = false;
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i].Bracket == AgeBracket.Child0To5 &&
                    members[i].DaytimeLocation == DaytimeLocationType.Home)
                {
                    hasUnenrolledToddlerAtHome = true;
                    break;
                }
            }

            if (!hasUnenrolledToddlerAtHome)
                return;

            var eligibleSupervisors = new List<PersonAgent>();
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i].IsAdultMember || members[i].Age >= 18)
                {
                    if (members[i].DaytimeLocation == DaytimeLocationType.Home ||
                        members[i].DaytimeLocation == DaytimeLocationType.HomeWorkFromHome)
                    {
                        return;
                    }
                    eligibleSupervisors.Add(members[i]);
                }
            }

            if (eligibleSupervisors.Count == 0)
                return;

            for (int i = 0; i < eligibleSupervisors.Count; i++)
            {
                if (!eligibleSupervisors[i].IsEmployed)
                {
                    eligibleSupervisors[i].DaytimeLocation = DaytimeLocationType.Home;
                    return;
                }
            }

            int chosenIdx = (int)(PREACT.Math.Random.valueD * eligibleSupervisors.Count);
            if (chosenIdx >= eligibleSupervisors.Count)
                chosenIdx = eligibleSupervisors.Count - 1;

            eligibleSupervisors[chosenIdx].DaytimeLocation = DaytimeLocationType.Home;
        }

        public List<SynthesizedHousehold> SynthesizeEvacuationGroup(
            IReadOnlyList<SeedPoint> seedPoints)
        {
            List<SynthesizedHousehold> households = new List<SynthesizedHousehold>(seedPoints.Count);
            double expectedTotalVehicles = 0.0;

            for (int i = 0; i < seedPoints.Count; i++)
            {
                SeedPoint pt = seedPoints[i];
                SynthesizedHousehold hh = SynthesizeHousehold(pt.Id, pt.HhLon, pt.HhLat, pt.VehLon, pt.VehLat);
                households.Add(hh);
                expectedTotalVehicles += _specs[hh.Category].ExpectedVehiclesPerHousehold;
            }

            int targetVehicles = (int)Math.Round(expectedTotalVehicles);
            int currentVehicles = households.Sum(h => h.VehiclesAvailable);

            while (currentVehicles < targetVehicles && households.Count > 0)
            {
                SynthesizedHousehold candidate = households[(int)(PREACT.Math.Random.valueD * households.Count)];
                if (candidate.LicensedDrivers > candidate.VehiclesAvailable && candidate.VehiclesAvailable < 3)
                {
                    candidate.VehiclesAvailable++;
                    currentVehicles++;
                }
                else if (PREACT.Math.Random.valueD < 0.05 && candidate.VehiclesAvailable < 3)
                {
                    candidate.VehiclesAvailable++;
                    currentVehicles++;
                }
            }

            while (currentVehicles > targetVehicles && households.Count > 0)
            {
                SynthesizedHousehold candidate = households[(int)(PREACT.Math.Random.valueD * households.Count)];
                if (candidate.VehiclesAvailable > 0 &&
                    (candidate.LicensedDrivers == 0 || PREACT.Math.Random.valueD < 0.25))
                {
                    candidate.VehiclesAvailable--;
                    currentVehicles--;
                }
            }

            for (int i = 0; i < households.Count; i++)
            {
                SeedPoint pt = seedPoints[i];
                AssignVehiclesAndEvacMode(households[i], households[i].VehiclesAvailable, pt.VehLon, pt.VehLat);
            }

            return households;
        }

        private static void AssignVehiclesAndEvacMode(
            SynthesizedHousehold hh,
            int vehicles,
            double vehLon,
            double vehLat)
        {
            hh.VehiclesAvailable = vehicles;
            if (vehicles > 0)
            {
                hh.VehicleLon = vehLon;
                hh.VehicleLat = vehLat;
            }
            else
            {
                hh.VehicleLon = null;
                hh.VehicleLat = null;
            }

            int effectiveCars = hh.EffectiveVehicles;
            if (effectiveCars == 0)
            {
                hh.EvacMode = hh.HasMobilityImpaired
                    ? EvacuationMode.AssistedParatransit
                    : EvacuationMode.TransitOrWalk;
            }
            else if (hh.TotalPersons > effectiveCars * 5)
            {
                hh.EvacMode = EvacuationMode.SplitVehicle;
            }
            else
            {
                hh.EvacMode = EvacuationMode.SelfDrive;
            }
        }

        private static int SamplePropensityVehicles(SynthesizedHousehold hh, HouseholdTypeSpec spec)
        {
            int drivers = hh.LicensedDrivers;
            int workers = hh.EmployedCount;
            int kids = hh.ChildCount;

            double propensity = (drivers == 0 ? 0.05 : 0.65 + 0.45 * drivers)
                              + (0.25 * workers)
                              + (0.12 * kids);

            double[] adjusted = new double[4];
            adjusted[0] = spec.VehicleCountProbabilities[0] / System.Math.Max(0.25, propensity);
            adjusted[1] = spec.VehicleCountProbabilities[1] * propensity;
            adjusted[2] = spec.VehicleCountProbabilities[2] * propensity * (drivers >= 2 ? 1.45 : 0.45);
            adjusted[3] = spec.VehicleCountProbabilities[3] * propensity * (drivers >= 3 ? 1.80 : 0.30);

            CDFSampler<int> sampler = new CDFSampler<int>(adjusted, new int[] { 0, 1, 2, 3 });
            return sampler.DrawSample();
        }

        private static int SampleAdultAge(HouseholdTypeSpec spec)
        {
            AgeBracket bracket = spec.AdultAgeSampler != null
                ? spec.AdultAgeSampler.DrawSample()
                : AgeBracket.Adult35To64;

            switch (bracket)
            {
                case AgeBracket.YoungAdult18To24:
                    return 18 + (int)(PREACT.Math.Random.valueD * 7);
                case AgeBracket.Adult25To34:
                    return 25 + (int)(PREACT.Math.Random.valueD * 10);
                case AgeBracket.Adult35To64:
                    return 35 + (int)(PREACT.Math.Random.valueD * 30);
                case AgeBracket.Senior65To79:
                    return 65 + (int)(PREACT.Math.Random.valueD * 15);
                case AgeBracket.Senior80Plus:
                    return 80 + (int)(PREACT.Math.Random.valueD * 16);
                default:
                    return 40;
            }
        }

        private static PersonAgent CreateAdultOrYoungAdultAgent(
            int personIdx,
            bool isAdultMember,
            int age,
            HouseholdTypeSpec spec)
        {
            int rateIdx;
            if (age <= 24) rateIdx = 0;
            else if (age <= 34) rateIdx = 1;
            else if (age <= 64) rateIdx = 2;
            else if (age <= 79) rateIdx = 3;
            else rateIdx = 4;

            int impIdx;
            if (age <= 64) impIdx = 0;
            else if (age <= 79) impIdx = 1;
            else impIdx = 2;

            AgeBracket bracket;
            switch (rateIdx)
            {
                case 0: bracket = AgeBracket.YoungAdult18To24; break;
                case 1: bracket = AgeBracket.Adult25To34; break;
                case 2: bracket = AgeBracket.Adult35To64; break;
                case 3: bracket = AgeBracket.Senior65To79; break;
                default: bracket = AgeBracket.Senior80Plus; break;
            }

            bool impaired = PREACT.Math.Random.valueD < spec.ImpairedRates[impIdx];
            double licProb = impaired ? spec.LicenseRates[rateIdx] * 0.25 : spec.LicenseRates[rateIdx];
            bool hasLicense = PREACT.Math.Random.valueD < licProb;

            bool employed = PREACT.Math.Random.valueD < spec.EmploymentRates[rateIdx];
            DaytimeLocationType daytimeLoc = DaytimeLocationType.Home;
            if (employed)
            {
                daytimeLoc = PREACT.Math.Random.valueD < spec.WorkFromHomeRate
                    ? DaytimeLocationType.HomeWorkFromHome
                    : DaytimeLocationType.Workplace;
            }

            return new PersonAgent
            {
                PersonIndex = personIdx,
                IsAdultMember = isAdultMember,
                Age = age,
                Bracket = bracket,
                HasDriversLicense = hasLicense,
                IsEmployed = employed,
                IsMobilityImpaired = impaired,
                DaytimeLocation = daytimeLoc
            };
        }

        private static double SampleGaussian(double mean, double stdDev)
        {
            double u1 = Math.Max(1e-12, PREACT.Math.Random.valueD);
            double u2 = PREACT.Math.Random.valueD;
            double z0 = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            return mean + z0 * stdDev;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static HouseholdCategory ParseCategory(string raw, int lineNum)
        {
            string normalized = raw.Trim().ToLowerInvariant();
            switch (normalized)
            {
                case "single_wo_children":
                    return HouseholdCategory.SingleWithoutChildren;
                case "single_w_children_0-24":
                    return HouseholdCategory.SingleWithChildren0To24;
                case "single_w_children_25p":
                    return HouseholdCategory.SingleWithChildren25Plus;
                case "couple_wo_children":
                    return HouseholdCategory.CoupleWithoutChildren;
                case "couple_w_children_0-24":
                    return HouseholdCategory.CoupleWithChildren0To24;
                case "couple_w_children_25p":
                    return HouseholdCategory.CoupleWithChildren25Plus;
                case "others_wo_children":
                    return HouseholdCategory.OthersWithoutChildren;
                case "others_w_children_0-24":
                    return HouseholdCategory.OthersWithChildren0To24;
                case "others_w_children_25p":
                    return HouseholdCategory.OthersWithChildren25Plus;
                default:
                    throw new InvalidDataException("Unknown household_type '" + raw + "' on line " + lineNum + ".");
            }
        }

        private static string GetString(string[] cells, Dictionary<string, int> cols, string colName)
        {
            int idx;
            if (!cols.TryGetValue(colName, out idx) || idx >= cells.Length)
                throw new InvalidDataException("Missing required column '" + colName + "'.");
            return cells[idx].Trim();
        }

        private static double GetDouble(string[] cells, Dictionary<string, int> cols, string colName, double defaultValue = 0.0)
        {
            int idx;
            if (!cols.TryGetValue(colName, out idx) || idx >= cells.Length)
                throw new InvalidDataException("Missing required column '" + colName + "'.");

            string raw = cells[idx].Trim();
            if (string.IsNullOrEmpty(raw))
                return defaultValue;

            return double.Parse(raw, CultureInfo.InvariantCulture);
        }

        /*private static double GetDoubleAny(string[] cells, Dictionary<string, int> cols, string[] candidates, double defaultValue = 0.0)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                int idx;
                if (cols.TryGetValue(candidates[i], out idx))
                {
                    if (idx >= cells.Length) return defaultValue;
                    string raw = cells[idx].Trim();
                    return string.IsNullOrEmpty(raw) ? defaultValue : double.Parse(raw, CultureInfo.InvariantCulture);
                }
            }
            throw new InvalidDataException("Missing required column (tried: " + string.Join(", ", candidates) + ").");
        }*/
    }

    public sealed class SeedPoint
    {
        public string Id { get; set; } = string.Empty;
        public double HhLon { get; set; }
        public double HhLat { get; set; }
        public double VehLon { get; set; }
        public double VehLat { get; set; }
    }
}
