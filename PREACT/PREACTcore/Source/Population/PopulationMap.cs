//This file is part of PREACT Copyright (C) 2025 Jonathan Wahlqvist
//WUIPlatform is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by
//the Free Software Foundation, either version 3 of the License, or (at your option) any later version.
//This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
//MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GNU General Public License for more details.
//You should have received a copy of the GNU General Public License along with this program.  If not, see <http://www.gnu.org/licenses/>.

using System.Collections.Generic;
using System.IO;
using PREACT.Input;
using PREACT.Math;

namespace PREACT.Population
{
    public class PopulationMap
    {
        //TODO
        public Vector2d _lowerLeftLatLong;
        public Vector2d _size;
        public Vector2int _cells;
        public float _cellSize;
        private int _totalPopulation;
        public int _totalActiveCells;
        public int[] _cellPopulations;
        public Vector2d[] _cellRoadAccessLatLon;
        public  double _cellArea;
        private bool[] _mask;
        public bool[] Mask {  get =>_mask; }

        public int TotalPopulation { get => _totalPopulation; }


        //not saved
        private bool _haveData;
        public bool HaveData { get => _haveData; }
        private bool _correctedForRoadAccess;
        public bool CorrectedForRoadAccess { get => _correctedForRoadAccess; }
        private string _filePath;
        public string FileName{ get => _filePath; }

        public PopulationMap()
        {
            _haveData = false;
            _correctedForRoadAccess = false;
        }

        /// <summary>
        /// Gets the total amount of persons inside this cell. Uses array index.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <returns></returns>
        public int GetPeopleCount(int x, int y)
        {
            return _cellPopulations[x + y * _cells.x];
        }

        /// <summary>
        /// Get number of persons in cell based on "world space" coordinates. Clamps to dimensions of defined area.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <returns></returns>
        public int GetPopulationSimulationSpace(double x, double y)
        {
            int xInt = (int)((x / _size.x) * _cells.x);
            int yInt = (int)((y / _size.y) * _cells.y);
            return GetPeopleCount(xInt, yInt);
        }

        public bool GetMaskValue(int x, int y)
        {
            return _mask[x + y * _cells.x];
        }

        public void CreateFromLocalGPW(Vector2d lowerLeftLatLon, Vector2d domainSize, LocalGPWData localGPWData, float cellSize, out bool success)
        {
            success = false;

            _lowerLeftLatLong = lowerLeftLatLon;
            _size = domainSize;
            _cellSize = cellSize;
            _cells = new Vector2int((int)(0.5f + _size.x / cellSize), (int)(0.5f + _size.y / cellSize));
            _size = new Vector2d(cellSize * _cells.x, cellSize * _cells.y); 
            _cellPopulations = new int[_cells.x * _cells.y];
            _cellRoadAccessLatLon = new Vector2d[_cells.x * _cells.y];
            _mask = new bool[_cells.x * _cells.y];
            _cellArea = cellSize * cellSize / (1000000d); // persons/square km
            _totalPopulation = 0;
            _totalActiveCells = 0;

            for (int y = 0; y < _cells.y; ++y)
            {
                double yPos = (y + 0.5) * cellSize;
                for (int x = 0; x < _cells.x; ++x)
                {
                    int index = x + y * _cells.x;
                    double xPos = (x + 0.5) * cellSize;
                    double density = localGPWData.GetDensitySimulationSpaceBilinear(new Vector2d(xPos, yPos));
                    int pop = 0;
                    //if data has negative values (NO_DATA) it should be zero
                    //else force at least one person if there is some density
                    if (density > 0.0)
                    {
                        pop = Mathf.Max(1, Mathf.RoundToInt((float)(_cellArea * density)));
                    }

                    _cellPopulations[index] = pop;
                    _totalPopulation += pop;
                    if (pop > 0)
                    {
                        ++_totalActiveCells;
                        _mask[index] = true;
                    }
                }
            }
            
            //the bilinear interpolation might not have conserved the amount of persons correctly, or we have masked off some persons
            //UPDATE: maybe issue to do this as the area of the GPW piece might be much larger than the area of interest
            if (localGPWData.TotalPopulation < _totalPopulation)
            {
                ScaleTotalPopulation(localGPWData.TotalPopulation);
            }     
            
            _haveData = true;
            success = true;
            _correctedForRoadAccess = false;
            //_filePath = simulationInput.Name;            
            Engine.Message(null, Engine.LogType.Log, "Created population map from local GPW data.");
        }

        public void UpdatePopulationMapBasedOnRoadAccess(SimulationData simulationData, Itinero.RouterDb routerDb)
        {
            int stuckPeople = 0;
            Itinero.Router router = new Itinero.Router(routerDb);
            for (int i = 0; i < _cellPopulations.Length; ++i)
            {
                if (_cellPopulations[i] > 0)
                {
                    int yIndex = i / _cells.x;
                    int xIndex = i - yIndex * _cells.x;
                    Vector2d cellCenterPos = new Vector2d((xIndex + 0.5f) * _cellSize, (yIndex + 0.5) * _cellSize);
                    Vector2d coord = simulationData.GetWGS84FromSimulationPosition(cellCenterPos);
                    Itinero.RouterPoint p = Traffic.RouteCreator.GetValidRouterPoint(router, coord, Itinero.Osm.Vehicles.Vehicle.Car.Fastest(), _cellSize);
                    if(p != null)
                    {
                        _cellRoadAccessLatLon[i].x = p.Latitude;
                        _cellRoadAccessLatLon[i].y = p.Longitude;                        
                    }  
                    else
                    {
                        stuckPeople += _cellPopulations[i];
                        //delete persons in the current cell since we are relocating them
                        _cellPopulations[i] = 0;
                    }
                }
            }

            if (stuckPeople > 0)
            {
                RelocateStuckPeople(stuckPeople);
            }

            _correctedForRoadAccess = true;
            //SaveToFile(_fileName);
        }

        public void ApplyMaskToPopulation()
        {
            int stuckPeople = 0;
            for (int i = 0; i < _cellPopulations.Length; ++i)
            {
                if (_cellPopulations[i] > 0 && _mask[i] == false)
                {
                    stuckPeople += _cellPopulations[i];
                    _cellPopulations[i] = 0;
                }
            }

            RelocateStuckPeople(stuckPeople);
        }

        /// <summary>
        /// Relocates stuck persons (no route in cell), relocation based on ratio between persons in cell / total persons, so relative density is conserved
        /// </summary>
        /// <param name="stuckPeople"></param>
        private void RelocateStuckPeople(int stuckPeople)
        {
            if (stuckPeople > 0)
            {
                int oldTotalPopulation = _totalPopulation;
                int remainingPop = _totalPopulation - stuckPeople;
                _totalPopulation = 0;
                _totalActiveCells = 0;
                for (int i = 0; i < _cellPopulations.Length; ++i)
                {
                    if (_cellPopulations[i] > 0)
                    {
                        float weight = _cellPopulations[i] / (float)remainingPop;
                        int extraPersonsToCell = Mathf.Max(1, Mathf.RoundToInt(weight * stuckPeople));
                        _cellPopulations[i] += extraPersonsToCell;
                        _totalPopulation += _cellPopulations[i];
                        ++_totalActiveCells;
                    }
                }

                if (_totalPopulation != oldTotalPopulation)
                {
                    ScaleTotalPopulation(oldTotalPopulation);
                }
            }
        }        

        /// <summary>
        /// Creates uniform population based on a pre-made population mask (made in painter).
        /// </summary>
        /// <param name="newTotalPopulation"></param>
        public void CreatePopulationFromMask(int newTotalPopulation)
        {
            _totalActiveCells = 0;
            for (int i = 0; i < _mask.Length; i++)
            {
                if(_mask[i] == true)
                {
                    ++_totalActiveCells;
                }
            }

            int peoplePerCell = Mathf.Max(1, Mathf.RoundToInt((float)newTotalPopulation / _totalActiveCells));
            _totalPopulation = 0;
            for (int i = 0; i < _mask.Length; i++)
            {
                _cellPopulations[i] = 0;
                if (_mask[i] == true)
                {                    
                    _cellPopulations[i] = peoplePerCell;
                    _totalPopulation += peoplePerCell;
                }
            }

            if(newTotalPopulation != _totalPopulation)
            {
                ScaleTotalPopulation(newTotalPopulation);
            }

            _haveData = true;
            //_populationData.Visualizer.CreatePopulationMapTexture(this);            
        }    

        /// <summary>
        /// Scales the actual poulation count from GPW down to desired amount of persons
        /// </summary>
        /// <param name="desiredPopulation"></param>
        /// <returns></returns>
        public void ScaleTotalPopulation(int desiredPopulation)
        {
            int newTotalPop = 0;
            List<int> activeCellIndices = new List<int>();
            for (int i = 0; i < _cellPopulations.Length; ++i)
            {
                if (_cellPopulations[i] > 0)
                {
                    float weight = _cellPopulations[i] / (float)_totalPopulation;
                    int newPop = Mathf.Max(1, (int)(weight * desiredPopulation));
                    _cellPopulations[i] = newPop;
                    newTotalPop += newPop;

                    //save all of the indices for later random distribution
                    activeCellIndices.Add(i);
                }
            }
            _totalPopulation = newTotalPop;

            //make sure we hit our target, if we have more persons than cells we should always be lower if not matching since we are flooring the int
            if(desiredPopulation > _totalPopulation)
            {
                int loopCount = desiredPopulation - _totalPopulation;
                for (int i = 0; i < loopCount; i++)
                {
                    int randomIndex = Random.Range(0, activeCellIndices.Count);
                    ++_cellPopulations[activeCellIndices[randomIndex]];
                    ++_totalPopulation;
                }
            }
            //this can happen when we have too many active cells
            else if(desiredPopulation < _totalPopulation)
            {
                int loopCount = _totalPopulation - desiredPopulation;
                for (int i = 0; i < loopCount; i++)
                {
                    int randomIndex = Random.Range(0, activeCellIndices.Count);
                    --_cellPopulations[activeCellIndices[randomIndex]];
                    --_totalPopulation;
                    if(_cellPopulations[activeCellIndices[randomIndex]] < 1)
                    {
                        activeCellIndices.RemoveAt(randomIndex);
                    }
                }
                _totalActiveCells = activeCellIndices.Count;
            }

            Engine.Message(null, Engine.LogType.Log, "Re-scaled the population map to " + desiredPopulation + " persons.");
            //_populationData.Visualizer.CreatePopulationMapTexture(this);          
        }

        public void SaveToFile(string filePath)
        {
            string[] data = new string[9];

            data[0] = _lowerLeftLatLong.x.ToString();
            data[1] = _lowerLeftLatLong.y.ToString();
            data[2] = _size.x.ToString();
            data[3] = _size.y.ToString();
            data[4] = _cells.x.ToString();
            data[5] = _cells.y.ToString();
            data[6] = _cellSize.ToString();
            data[7] = _totalPopulation.ToString();
            data[8] = "";
            for (int i = 0; i < _cellPopulations.Length; i++)
            {
                data[8] += _cellPopulations[i] + " ";
            }

            File.WriteAllLines(filePath, data);
            Engine.Message(null, Engine.LogType.Log, "Saved population map to " + filePath);
        }

        public void SavePopulationMask(string filePath)
        {
            string[] data = new string[9];

            data[0] = _lowerLeftLatLong.x.ToString();
            data[1] = _lowerLeftLatLong.y.ToString();
            data[2] = _size.x.ToString();
            data[3] = _size.y.ToString();
            data[4] = _cells.x.ToString();
            data[5] = _cells.y.ToString();
            data[6] = _cellSize.ToString();
            data[7] = _totalPopulation.ToString();
            data[8] = "";
            for (int i = 0; i < _mask.Length; i++)
            {
                data[8] += _mask[i] == true ? 1 + " " : 0 + " ";
            }

            File.WriteAllLines(filePath, data);
            Engine.Message(null, Engine.LogType.Log, "Saved population map mask to " + filePath);
        }

        public bool LoadPopulationMask(string populationMaskFile)
        {
            string[] d = File.ReadAllLines(populationMaskFile);

            bool success = false;
            if (d.Length == 9)
            {
                _totalActiveCells = 0;
                double.TryParse(d[0], out _lowerLeftLatLong.x);
                double.TryParse(d[1], out _lowerLeftLatLong.y);
                double.TryParse(d[2], out _size.x);
                double.TryParse(d[3], out _size.y);
                int temp;
                int.TryParse(d[4], out temp);
                _cells.x = temp;
                int.TryParse(d[5], out temp);
                _cells.y = temp;
                float.TryParse(d[6], out _cellSize);
                _cellArea = _cellSize * _cellSize / 1000000d; // persons/square km
                int.TryParse(d[7], out _totalPopulation);
                _mask = new bool[_cells.x * _cells.y];
                string[] dummy = d[8].Split(' ');
                for (int i = 0; i < _mask.Length; ++i)
                {
                    int input;
                    int.TryParse(dummy[i], out input);
                    if (input == 1)
                    {
                        _mask[i] = true;
                    }
                }
                //_populationData.Visualizer.CreatePopulationMapMaskTexture(this);
                success = true;
                Engine.Message(null, Engine.LogType.Log, " Loaded population map mask from file " + populationMaskFile + ".");
            }
            else
            {
                Engine.Message(null, Engine.LogType.Warning, " Population data not valid for current map.");
            }

            return success;
        }

        public void LoadFromFile(string path, out bool success)
        {
            string[] d = File.ReadAllLines(path);

            success = false;
            if (d.Length == 9)
            {
                _totalActiveCells = 0;
                double.TryParse(d[0], out _lowerLeftLatLong.x);
                double.TryParse(d[1], out _lowerLeftLatLong.y);
                double.TryParse(d[2], out _size.x);
                double.TryParse(d[3], out _size.y);
                int temp;
                int.TryParse(d[4], out temp);
                _cells.x = temp;
                int.TryParse(d[5], out temp);
                _cells.y = temp;
                float.TryParse(d[6], out _cellSize);
                _cellArea = _cellSize * _cellSize / 1000000d; // persons/square km
                int.TryParse(d[7], out _totalPopulation);
                _cellPopulations = new int[_cells.x * _cells.y];
                _mask = new bool[_cells.x * _cells.y];                
                string[] dummy = d[8].Split(' ');
                for (int i = 0; i < _cellPopulations.Length; ++i)
                {
                    int.TryParse(dummy[i], out _cellPopulations[i]);
                    if(_cellPopulations[i] > 0)
                    {
                        _mask[i] = true;
                        ++_totalActiveCells;
                    }
                }
                _cellRoadAccessLatLon = new Vector2d[_cells.x * _cells.y];
                //_populationData.Visualizer.CreatePopulationMapTexture(this);
                //_populationData.Visualizer.CreatePopulationMapMaskTexture(this);
                _haveData = true;
                _correctedForRoadAccess = false;
                success = true;           
                _filePath = Path.GetFileNameWithoutExtension(path);
                Engine.Message(null, Engine.LogType.Log, " Loaded population from file " + path + ".");
            }
            else
            {
                Engine.Message(null, Engine.LogType.Warning, " Population data not valid for current map.");
            }
        }

        public static void CreatePopulation(int totalPeopleCountTarget, string worldPopFilePath, string outputFilePath, Itinero.RouterDb routerDb, Evacuation.HouseholdDemographics householdDemographics, out bool success)
        {
            success = false;

            int xDim, yDim;
            double xSize, ySize;
            float[] peopleCountRaw;
            double[] GT = new double[6];

            string wkt;
            OSGeo.OSR.SpatialReference utm;            

            using (OSGeo.GDAL.Dataset tif = OSGeo.GDAL.Gdal.Open(worldPopFilePath, OSGeo.GDAL.Access.GA_ReadOnly))
            {
                wkt = tif.GetProjection();
                utm = new OSGeo.OSR.SpatialReference(wkt);

                xDim = tif.RasterXSize; //cell count
                yDim = tif.RasterYSize;            
                
                //assume these contain UTM coordinates                
                tif.GetGeoTransform(GT);

                xSize = GT[1]; //meters
                ySize = GT[5];

                OSGeo.GDAL.Band band = tif.GetRasterBand(1);
                peopleCountRaw = new float[xDim * yDim];
                band.ReadRaster(0, 0, xDim, yDim, peopleCountRaw, xDim, yDim, 0, 0);
            }

            //find "valid" cells with at least one full person that connect to road network
            OSGeo.OSR.SpatialReference wgs84 = new OSGeo.OSR.SpatialReference("");
            wgs84.SetWellKnownGeogCS("WGS84");
            OSGeo.OSR.CoordinateTransformation utmToWGS84 = new OSGeo.OSR.CoordinateTransformation(utm, wgs84);
            double[] inout = new double[2];
            Itinero.Router router = new Itinero.Router(routerDb);
            float totalPeopleRaw = 0;
            int totalValidPeople = 0;
            int[] peopleCount = new int[peopleCountRaw.Length]; //want to save a clean integer copy of population count
            List<int> validCellIndices = new List<int>();
            List<Vector2d> validNetworkLatLons = new List<Vector2d>();

            //tally up all persons for scaling and diagnostics
            for(int i = 0; i < peopleCountRaw.Length; i++)
            {
                float peopleInCellRaw = peopleCountRaw[i];
                //tally up persons raw
                if (peopleInCellRaw > 0)
                {
                    totalPeopleRaw += peopleInCellRaw;
                }
            }
            Engine.Message(null, Engine.LogType.Log, $"Provided population raster contains {totalPeopleRaw} persons (raw).");
            float scalingFactor = totalPeopleCountTarget  <= 0 ? 1.0f : totalPeopleCountTarget / totalPeopleRaw;
            float totalPeopleRawScaled = totalPeopleRaw * scalingFactor;            

            int linearIndex = 0;
            for (int yIndex = 0; yIndex < yDim; yIndex++)
            {
                for (int xIndex = 0; xIndex < xDim; xIndex++)
                {
                    float peopleInCellRawScaled = peopleCountRaw[linearIndex] * scalingFactor;
                    int cellPeople = (int)peopleInCellRawScaled;
                    if (cellPeople > 0)
                    {
                        double xPixelCenter = xIndex + 0.5;
                        double yLineCenter = yIndex + 0.5;

                        //https://gdal.org/en/stable/tutorials/geotransforms_tut.html
                        double X_geo = GT[0] + xIndex * GT[1] + yIndex * GT[2];
                        double Y_geo = GT[3] + xIndex * GT[4] + yIndex * GT[5];
                        inout[0] = X_geo;
                        inout[1] = Y_geo;
                        utmToWGS84.TransformPoint(inout);
                        Vector2d latLon = new Vector2d(inout[0], inout[1]);

                        //make sure position is valid
                        Itinero.RouterPoint latLonOnNetwork = Traffic.RouteCreator.GetValidRouterPoint(router, latLon, Itinero.Osm.Vehicles.Vehicle.Car.Fastest(), (float)xSize * 2); //multiplied by two as it is better to place them locally rather than place them later based on weight
                        if (latLonOnNetwork != null)
                        {
                            totalValidPeople += cellPeople;
                            peopleCount[linearIndex] = cellPeople;
                            validCellIndices.Add(linearIndex);
                            validNetworkLatLons.Add(new Vector2d(latLonOnNetwork.Latitude, latLonOnNetwork.Longitude)); 
                        }                        
                    }

                    ++linearIndex;
                }
            }
            int totalUnvalidPeople = (int)(0.5f + totalPeopleRawScaled - totalValidPeople);
            Engine.Message(null, Engine.LogType.Log, $"{totalValidPeople} persons could be placed in cells that are valid (attached to road network), the rest ({totalUnvalidPeople} persons) will be distributed based on valid cell weights and random distribution for remainders.");

            //calculate weight of valid cells and add non-valid cells persons            
            int unvalidPeoplePlaced = 0;
            for (int i = 0; i < validCellIndices.Count; ++i)
            {
                int index = validCellIndices[i];
                float weight = peopleCount[index] / (float)totalValidPeople;
                int peopleToAddToCell = (int)(weight * totalUnvalidPeople);

                unvalidPeoplePlaced += peopleToAddToCell;
                peopleCount[index] += peopleToAddToCell;
            }
            totalUnvalidPeople -= unvalidPeoplePlaced;
            Engine.Message(null, Engine.LogType.Log, $"{unvalidPeoplePlaced} persons could be placed in cells based on cell weight, the remaining {totalUnvalidPeople} persons will be placed randomly.");

            //we likely have a small remainder due to rounding of weights, just place them randomly            
            for (int i = 0; i < totalUnvalidPeople; i++)
            {
                ++totalValidPeople;
                int randomIndex = Random.Range(0, validCellIndices.Count);
                randomIndex = validCellIndices[randomIndex];
                ++peopleCount[randomIndex];
            }

            //save the data to csv
            using (StreamWriter sW = new StreamWriter(outputFilePath))
            {
                int controlTotalPeople = 0;
                int totalHouseholds = 0;

                sW.WriteLine("OriginLat,OriginLon,AccessLat,AccessLon,People");            

                for (int i = 0; i < validCellIndices.Count; i++)
                {
                    int index = validCellIndices[i];
                    int row = index / xDim;
                    int col = index % xDim;
                    double xPixelCenter = col + 0.5;
                    double yLineCenter = row + 0.5;
                    double xGeo = GT[0] + (xPixelCenter * GT[1]) + (yLineCenter * GT[2]);
                    double yGeo = GT[3] + (xPixelCenter * GT[4]) + (yLineCenter * GT[5]);

                    //now create actual households
                    int peopleWithoutHouseHold = peopleCount[index];
                    List<int> householdCounts = new List<int>();
                    while (peopleWithoutHouseHold > 0)
                    {
                        int peopleInThisHousehold = householdDemographics.SampleHouseholdSize();
                        if (peopleInThisHousehold > peopleWithoutHouseHold)
                        {
                            peopleInThisHousehold = peopleWithoutHouseHold;
                        }
                        householdCounts.Add(peopleInThisHousehold);
                        peopleWithoutHouseHold -= peopleInThisHousehold;
                        controlTotalPeople += peopleInThisHousehold;
                    }
                    totalHouseholds += householdCounts.Count;

                    //place them inside cell
                    Vector2d rasterCenter = new Vector2d(xGeo, yGeo);
                    Vector2d latLonOnNetwork = validNetworkLatLons[i];

                    for (int j = 0; j < householdCounts.Count; ++j)
                    {
                        Vector2d householdStartPos = rasterCenter;
                        householdStartPos.x += xSize * Random.Range(-0.5f, 0.5f);
                        householdStartPos.y += ySize * Random.Range(-0.5f, 0.5f);
                        inout[0] = householdStartPos.x;
                        inout[1] = householdStartPos.y;
                        utmToWGS84.TransformPoint(inout);

                        sW.WriteLine($"{inout[0]},{inout[1]},{latLonOnNetwork.x},{latLonOnNetwork.y},{householdCounts[j]}");
                    }
                }

                success = true;
                Engine.Message(null, Engine.LogType.Log, $"Generated and saved population to file {outputFilePath}, totalling {controlTotalPeople} persons in {totalHouseholds} households.");
            }
        }

        public void CreatePopulation(int minHouseholdSize, int maxHouseholdSize, SimulationData simulationData, string outputFilePath, out bool success)
        {
            success = false;

            using (StreamWriter sW = new StreamWriter(outputFilePath))
            {
                sW.WriteLine("OriginLat,OriginLon,AccessLat,AccessLon,People");

                for (int i = 0; i < _cellRoadAccessLatLon.Length; i++)
                {
                    if (_cellPopulations[i] > 0)
                    {
                        int peopleWithoutHouseHold = _cellPopulations[i];
                        List<int> householdCounts = new List<int>();
                        while (peopleWithoutHouseHold > 0)
                        {
                            int p = Random.Range(minHouseholdSize, maxHouseholdSize + 1);
                            if (p > peopleWithoutHouseHold)
                            {
                                p = peopleWithoutHouseHold;
                            }
                            householdCounts.Add(p);
                            peopleWithoutHouseHold -= p;
                        }

                        int yIndex = i / _cells.x;
                        int xIndex = i - yIndex * _cells.x;
                        Vector2d nodeCenter = new Vector2d((xIndex + 0.5f) * _cellSize, (yIndex + 0.5) * _cellSize);
                        for (int j = 0; j < householdCounts.Count; ++j)
                        {
                            Vector2d householdStartPos = nodeCenter;
                            householdStartPos.x += _cellSize * Random.Range(-0.5f, 0.5f);
                            householdStartPos.y += _cellSize * Random.Range(-0.5f, 0.5f);
                            Vector2d householdStartLatLon = simulationData.GetWGS84FromSimulationPosition(householdStartPos);

                            double goalLat = _cellRoadAccessLatLon[i].x;
                            double goalLon = _cellRoadAccessLatLon[i].y;
                            sW.WriteLine(householdStartLatLon.x + "," + householdStartLatLon.y + "," + _cellRoadAccessLatLon[i].x + "," + _cellRoadAccessLatLon[i].y + "," + householdCounts[j]);
                        }
                    }
                }

                success = true;
                Engine.Message(null, Engine.LogType.Log, "Generated and saved population to file " + outputFilePath);
            }
        }
    }
}

