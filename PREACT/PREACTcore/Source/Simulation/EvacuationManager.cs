using PREACT.Math;
using PREACT.Math;
using System.Collections.Generic;
using PREACT.Input;
using PREACT.Pedestrian;
using PREACT.Wildfire;
using PREACT.Traffic;
using System.Diagnostics;
using System.IO;
using PREACT.Events;

namespace PREACT.Evacuation
{
    public class EvacuationManager
    {
        Simulation _simulation;
        private TrafficModule _trafficModule;
        private PedestrianModule _pedestrianModule;
        private TriggerBufferModule _triggerBufferModule;


        private Stopwatch _pathfindingStopwatch = new Stopwatch();
        private Stopwatch _roadClosureStopwatch = new Stopwatch();


        PREACTInput _input;
        Dictionary<string, EvacuationBehavior> _evacuationBehaviors;
        EvacuationGroup _defaultEvacuationGroup;        
        Dictionary<string, EvacuationDestination> _evacuationDestinationsDict;
        List<EvacuationDestination> _evacuationDestinations;
        List<EvacuationDestination> _availableEvacuationDestinations;
        Dictionary<string, EvacuationGroup> _evacuationGroups;
        Demographics _defaultDemographics;

        public PedestrianModule PedestrianModule { get => _pedestrianModule; }
        public TrafficModule TrafficModule { get => _trafficModule; }
        public TriggerBufferModule TriggerBufferModule { get => _triggerBufferModule; }

        //Data, move?
        public List<EvacuationDestination> Destinations { get => _evacuationDestinations; }
        public Demographics DefaultDemographics { get => _defaultDemographics; }
        Dictionary<string, HouseholdDemographics> _householdDemographics;
        Dictionary<string, VehicleDemographics> _vehicleDemographics;
        Dictionary<string, Demographics> _demographics;

        List<PREACTEvent> _events;

        public EvacuationManager(Simulation simulation)
        {
            _simulation = simulation;
            _input = _simulation.Input;

            _vehicleDemographics = VehicleDemographics.CreateVehicleDemographicsFromInput(_input.RootFolder, _input.Population.VehicleDemographics);
            _householdDemographics = HouseholdDemographics.CreateHouseholdDemographicsFromInput(_input.RootFolder, _input.Population.HouseholdDemographics);
            _demographics = Demographics.CreateDemographicsFromInput(_input.Population.Demographics, _householdDemographics, _vehicleDemographics);
            SetDefaulDemographics(_demographics);

            _evacuationDestinationsDict = EvacuationDestination.CreateEvacacuationDestinationsFromInput(_simulation, _input.Evacuation.EvacuationDestinationInputs);
            
            _evacuationBehaviors = EvacuationBehavior.CreateBehaviorsFromInput(_simulation, _input.Evacuation.EvacuationBehaviorInputs, _input.Evacuation.ResponseCurves);
            _evacuationGroups = EvacuationGroup.CreateGroupsFromInput(_input.Evacuation.EvacuationGroupInputs, _evacuationBehaviors, _evacuationDestinationsDict, _input.Evacuation.ResponseCurves, _demographics, _simulation);
            SetDefaulEvacuationtGroup(); //just sets default group fallback
            BuildEvacuationDestinationList(); //duplicate of destination but in an array, needed for random pull of destination
            BuildAvailableEvacuationDestinations();

            _events = new List<PREACTEvent>(_input.Events.BlockDestinationEventInputs.Count + _input.Events.EvacuationOrderEventInputs.Count);
            for (int i = 0; i < _input.Events.EvacuationOrderEventInputs.Count; i++)
            {
                EvacuationOrderEventInput evacEvent = _input.Events.EvacuationOrderEventInputs[i];
                double simTime = _simulation.Time.GetSimulationTime(evacEvent.TriggerDateTime);
                _events.Add(new EvacuationOrderEvent(evacEvent, simTime, _evacuationGroups));
            }
            for (int i = 0; i < _input.Events.BlockDestinationEventInputs.Count; i++)
            {
                //_events.Add(new BlockDestination(_input.Events.BlockDestinationEventInputs[i]));
            }
        }       
        
        public void Step()
        {
            UpdateEvents();
        }

        public void PostStep()
        {

            //check for distance to wildfire front, affect evacuees
            if(_simulation.Hazards.Wildfire != null)
            {
                _pedestrianModule.ReactToWildfire(_simulation.Time.SimulationTime);
            }            

            //handle all damage/impact on road network
            AffectRoadNetwork();

            //check if any destination has been blocked by fire, this is done after everything has progressed the current time step
            UpdateDestinationsWildfireStatus();

            //inject vehicleCount from all sources
            HandleNewVehicles();
        }

        private void UpdateEvents()
        {
            for (int i = 0; i < _events.Count; i++)
            {
                if (!_events[i].Triggered && _simulation.Time.SimulationTime >= _events[i].TriggerSimulationTime)
                {
                    _events[i].TriggerEvent(_simulation);
                }
            }
        }

        private void AffectRoadNetwork()
        {
            //handle any fire effects on road network
            if (_simulation.Hazards.Wildfire != null)
            {
                if (_trafficModule != null)
                {
                    _roadClosureStopwatch.Start();
                    _trafficModule.HandleIgnitedFireCells(_simulation.Hazards.Wildfire.GetIgnitedFireCells());
                    _roadClosureStopwatch.Stop();
                }
                _simulation.Hazards.Wildfire.ConsumeIgnitedFireCells();
            }
        }

        private void HandleNewVehicles()
        {
            //handle/inject _vehicleCount that arrived this timestep
            if (_trafficModule != null)
            {
                _pathfindingStopwatch.Start();
                _trafficModule.HandleNewVehicles();
                _pathfindingStopwatch.Stop();
            }
        }

        public List<SimulationModule> CreateModules(WeatherManager weather, TimeManager time, out bool success)
        {
            List<SimulationModule> createdModules = new List<SimulationModule>();

            CreatePedestrianModule(_simulation, _input, weather, time, out success);
            if(success && _pedestrianModule != null)
            {
                createdModules.Add(_pedestrianModule);
            }
            else
            {
                return createdModules;
            }

            CreateTrafficModule(_simulation, _input, weather, time, out success);
            if (success && _trafficModule != null)
            {
                createdModules.Add(_trafficModule);
            }
            else
            {
                return createdModules;
            }

            return createdModules;
        }

        private void CreatePedestrianModule(Simulation simulation, PREACTInput input, WeatherManager weather, TimeManager time, out bool success)
        {
            success = false;

            if (_input.PedestrianModule.Enabled)
            {
                if (_input.PedestrianModule.Module == PedestrianModuleInput.PedestrianModules.JupedSimSUMO)
                {
                    //placeholder for JupedSim
                }
                else if (_input.PedestrianModule.Module == PedestrianModuleInput.PedestrianModules.MacroHouseholdSim)
                {
                    _pedestrianModule = new MacroHouseholdSim(simulation);                    
                    Engine.Message(simulation, Engine.LogType.Log, "Pedestrian module MacroPedestrianSim initiated.");
                }
            }
            else
            {
                success = true;
                Engine.Message(simulation, Engine.LogType.Log, "No pedestrian module was enabled.");
            }

            if(_pedestrianModule != null)
            {
                success = true;
            }
        }

        private void CreateTrafficModule(Simulation simulation, PREACTInput input, WeatherManager weather, TimeManager time, out bool success)
        {
            success = false;

            if (_input.TrafficModule.Enabled)
            {
                if (_input.TrafficModule.Module == TrafficModuleInput.TrafficModules.SUMO)
                {
                    _trafficModule = new SUMOModule(simulation, out success);
                    if (success)
                    {
                        Engine.Message(simulation, Engine.LogType.Log, "Traffic module SUMO initiated.");
                    }
                    else
                    {
                        _trafficModule = null;
                    }
                }
                else
                {
                    _trafficModule = new MacroTrafficSim(simulation);
                    Engine.Message(simulation, Engine.LogType.Log, "Traffic module MacroTrafficSim initiated.");
                }
            }
            else
            {
                success = true;
                Engine.Message(simulation, Engine.LogType.Log, "No traffic module was enabled.");
            }

            if (_trafficModule != null)
            {
                success = true;
            }
        }

        public void CreateAndRunTriggerBufferModule(Simulation simulation, PREACTInput input, WeatherManager weather, TimeManager time)
        {
            if (_input.TriggerBufferModule.Enabled)
            {
                if (_input.TriggerBufferModule.Module == TriggerBufferModuleInput.TriggerBufferModules.kPERIL)
                {
                    if (!_input.WildfireModule.Enabled && !_input.TriggerBufferModule.kPERILInput.CalculateROSFromBehave)
                    {
                        Engine.Message(simulation, Engine.LogType.Warning, "Can't run kPERIL without fire module (user set not to use BEHAVE).");
                        return;
                    }
                    else
                    {
                        if (_input.TriggerBufferModule.kPERILInput.CalculateROSFromBehave)
                        {
                            _triggerBufferModule = new kPERIL(_input.WildfireModule.Data.LandscapeData, time.SimulationTime, _input.WildfireModule.Data.WuiArea, _input.TriggerBufferModule.kPERILInput.MidflameWindspeed, 0f, _input.WildfireModule.Data.InitialFuelMoistureData, _input.WildfireModule.Data.FuelModelsData);
                        }
                        else
                        {
                            _triggerBufferModule = new kPERIL(time.SimulationTime, _input.WildfireModule.Data.WuiArea, _input.TriggerBufferModule.kPERILInput.MidflameWindspeed, 0f, simulation.Hazards.Wildfire.GetMaxROS(), simulation.Hazards.Wildfire.GetMaxROSAzimuth());
                        }
                        _triggerBufferModule.Run();
                        string outputFilePath = Path.Combine(simulation.Engine.OutputFolder, simulation.SimulationIndex + "_" + _input.TriggerBufferModule.kPERILInput.OutputName);
                        kPERIL.SaveToFile(_triggerBufferModule.TriggerBufferOutput, simulation.Hazards.Wildfire.GetCellSizeX(), outputFilePath);
                    }
                }
                else
                {

                }

                if (_triggerBufferModule != null)
                {
                    simulation.Output.AddTriggerBufferOutput(_triggerBufferModule.TriggerBufferOutput, simulation.SimulationIndex);
                }
            }
            else
            {
                Engine.Message(simulation, Engine.LogType.Log, "Trigger buffer module was enabled.");
            }
        }

        public void InsertNewCar(Vector2d startLatLon, EvacuationDestination evacuationGoal, uint numberOfPeopleInCar)
        {
            if (_trafficModule != null)
            {
                _trafficModule.InsertNewCar(startLatLon, evacuationGoal, numberOfPeopleInCar);
            }
        }

        int _runtimeDestinationCount = 0;
        public EvacuationDestination AddRuntimeDestination(Vector2d latLon)
        {
            EvacuationDestination eD = new EvacuationDestination(_simulation, latLon, "RuntimeDestination" + _runtimeDestinationCount);
            _evacuationDestinations.Add(eD);
            ++_runtimeDestinationCount;
            _simulation.Engine.UpdateEvacuationDestinations(_simulation, _evacuationDestinations);

            return eD;
        }

        public uint GetTotalEvacuated()
        {
            uint result = 0;
            foreach (EvacuationDestination eD in _evacuationDestinations)
            {
                result += eD.CurrentPeople;
            }

            return result;
        }

        public void UpdateDestinationsWildfireStatus()
        {
            if (!_input.WildfireModule.Enabled)
            {
                return;
            }

            foreach (EvacuationDestination eD in _evacuationDestinations)
            {
                if (!eD.Blocked)
                {
                    FireCellState cellState = _simulation.Hazards.Wildfire.GetFireCellState(eD.SimulationPos);
                    if (cellState == FireCellState.Ignited)
                    {
                        Engine.Message(_simulation, Engine.LogType.Log, " Destination blocked by fire: " + eD.Name);
                        BlockDestination(eD);
                    }
                }
            }
        }

        public void IssueEvacuationOrder(EvacuationOrderEvent evacuationOrderEvent)
        {            
            for (int i = 0; i < evacuationOrderEvent.EvacuationGroups.Count; ++i)
            {
                EvacuationGroup eG = evacuationOrderEvent.EvacuationGroups[i];
                _pedestrianModule.SendEvacuationSignal(_simulation.Time.SimulationTime, eG);
                Engine.Message(_simulation, Engine.LogType.Event, $"Group {eG.Name} was issued an evacuation order via user specified evacEvent ({evacuationOrderEvent.Name}).");
            }            
        }

        public void BlockDestinations(BlockDestinationEvent blockDestinationEvent)
        {
            for(int i = 0; i < blockDestinationEvent.Destinations.Count; ++i)
            {
                EvacuationDestination eD;
                if (_evacuationDestinationsDict.TryGetValue(blockDestinationEvent.Destinations[i], out eD))
                {
                    BlockDestination(eD);
                    Engine.Message(_simulation, Engine.LogType.Event, "Goal blocked by user specified evacEvent: " + eD.Name);
                }
                else
                {
                    Engine.Message(_simulation, Engine.LogType.Event, $"Could not block the destination {eD.Name} as it does not exist.");
                }
            }            
        }

        public void BlockDestination(EvacuationDestination blockedEvacDest)
        {
            blockedEvacDest.BlockDestination();
            UpdateEvacuationDestinations(blockedEvacDest);
        }

        private void UpdateEvacuationDestinations(EvacuationDestination evacDestThatTriggeredUpdate)
        {
            //check that we have at least one destination left
            bool allBlocked = true;
            _availableEvacuationDestinations.Clear();
            foreach (EvacuationDestination eD in _evacuationDestinations)
            {
                if (!eD.Blocked)
                {
                    _availableEvacuationDestinations.Add(eD);
                    allBlocked = false;
                }
            }
            if (allBlocked)
            {
                _simulation.Stop("All _destinations are unavailable, stopping simulation.", false);
                return;
            }

            //TODO: delay this as nobody can actually know that the destination is closed without arriving there, we need a signaling system and compliance system
            /*if (_trafficModule != null)
            {
                _trafficModule.UpdateDestinations();
            }*/

            if (evacDestThatTriggeredUpdate.GoalType == DestinationTypes.Shelter)
            {

            }
            else if (evacDestThatTriggeredUpdate.GoalType == DestinationTypes.Exit)
            {

            }       
        }

        private void BuildEvacuationDestinationList()
        {
            _evacuationDestinations = new List<EvacuationDestination>(_evacuationDestinationsDict.Count);
            foreach (EvacuationDestination eD in _evacuationDestinationsDict.Values)
            {
                _evacuationDestinations.Add(eD);
            }
        }

        private void BuildAvailableEvacuationDestinations()
        {
            _availableEvacuationDestinations = new List<EvacuationDestination>(_evacuationDestinations.Count);
            foreach(EvacuationDestination eD in _evacuationDestinations)
            {
                if(!eD.Blocked)
                {
                    _availableEvacuationDestinations.Add(eD);
                }
            }
        }

        private EvacuationDestination GetRandomEvacuationDestination()
        {
            int randomChoice = Random.Range(0, _evacuationDestinations.Count);
            return _evacuationDestinations[randomChoice];
        }

        private EvacuationDestination GetRandomAvailableEvacuationDestination()
        {
            int randomChoice = Random.Range(0, _availableEvacuationDestinations.Count);
            return _availableEvacuationDestinations[randomChoice];
        }

        private EvacuationDestination GetClosestEuclideanDestination(Vector2d currentLatLon, List<EvacuationDestination> destinationsToConsider)
        {
            double closestDistance = double.MaxValue;
            Vector2d simPos = _input.Simulation.Data.GetSimulationPosition(currentLatLon);
            EvacuationDestination pickedDestination = null;

            foreach (EvacuationDestination eD in destinationsToConsider)
            {
                Vector2d destPos = _input.Simulation.Data.GetSimulationPosition(eD.LatLon);
                double distance = Vector2d.SqrMagnitude(destPos - simPos);
                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    pickedDestination = eD;
                }
            }

            return pickedDestination;
        }

        private EvacuationDestination GetClosestEuclideanAvailableDestination(Vector2d currentLatLon)
        {
            EvacuationDestination pickedDestination = GetClosestEuclideanDestination(currentLatLon, _availableEvacuationDestinations);
            return pickedDestination;
        }

        private EvacuationDestination GetClosestEuclideanDestination(Vector2d currentLatLon)
        {
            EvacuationDestination pickedDestination = GetClosestEuclideanDestination(currentLatLon, _evacuationDestinations);
            return pickedDestination;
        }


        private void SetDefaulEvacuationtGroup()
        {
            foreach(EvacuationGroup eG in _evacuationGroups.Values)
            {
                if (eG.Default)
                {
                    _defaultEvacuationGroup = eG;
                    break;
                }
            }
        }

        private void SetDefaulDemographics(Dictionary<string, Demographics> demographics)
        {
            foreach(Demographics d in demographics.Values)
            {
                if(d.Default)
                {
                    _defaultDemographics = d;
                    break;
                }
            }
        }

        public EvacuationDestination GetEvacuationDestination(Vector2d latLon, EvacuationGroup evacuationGroup)
        {
            EvacuationDestination destination = null;

            if (evacuationGroup.DestinationChoice == DestinationChoices.EvacGroupProbability)
            {
                destination = evacuationGroup.GetProbableDestination();
            }
            else if (evacuationGroup.DestinationChoice == DestinationChoices.EvacGroupClosestEuclidean)
            {
                destination = evacuationGroup.GetClosestEuclideanDestination(latLon, _simulation);
            }
            else if (evacuationGroup.DestinationChoice == DestinationChoices.Random)
            {
                destination = GetRandomEvacuationDestination();

            }
            else //default to closest
            {
                destination = GetClosestEuclideanDestination(latLon);
            }

            if (destination == null)
            {
                Engine.Message(_simulation, Engine.LogType.SimulationError, "Issue with assigning evacuation destination, traffic simulation will not run.");
            }

            return destination;
        }

        public EvacuationGroup GetEvacuationGroup(Vector2d latLon, out bool insideGroup)
        {
            EvacuationGroup pickedGroup = _defaultEvacuationGroup;
            insideGroup = false;

            foreach (EvacuationGroup eG in _evacuationGroups.Values)
            {
                if (eG.LatLonBelongsToGroup(latLon, _simulation))
                {
                    pickedGroup = eG;
                    insideGroup = true;
                    break;
                }
            }

            return pickedGroup;
        }

        public EvacuationDestination GetBestAvailableDestination(EvacuationGroup evacuationGroup, Vector2d currentLatLon)
        {
            EvacuationDestination result = null;

            //TODO: actual priority pick based on random weight or proximity?
            for (int i = 0; i < evacuationGroup.Destinations.Count; ++i)
            {
                if (!evacuationGroup.Destinations[i].Blocked)
                {
                    result = evacuationGroup.Destinations[i];
                    break;
                }
            }     

            //all group choices are blocked, pick something else
            if(result == null)
            {
                result = GetClosestEuclideanAvailableDestination(currentLatLon);
            }

            return result;
        }

        public EvacuationDestination GetBestAvailableDestination(Vector2d currentSimulationPos)
        {
            Vector2d currentLatLon = _simulation.Spatial.GetWGS84FromSimulationPosition(currentSimulationPos);
            EvacuationDestination result = GetClosestEuclideanAvailableDestination(currentLatLon);
            return result;
        }

        public void PostRun(Stopwatch simStopwatch)
        {
            Engine.Message(_simulation, Engine.LogType.Log, "Total time spent on road closures [s]:" + _roadClosureStopwatch.ElapsedMilliseconds * 0.001 + string.Format(" [{0}%]", (int)(100.0 * _roadClosureStopwatch.ElapsedMilliseconds / simStopwatch.ElapsedMilliseconds)));
            Engine.Message(_simulation, Engine.LogType.Log, "Total time spent on initial traffic route pathfinding [s]:" + _pathfindingStopwatch.ElapsedMilliseconds * 0.001 + string.Format(" [{0}%]", (int)(100.0 * _pathfindingStopwatch.ElapsedMilliseconds / simStopwatch.ElapsedMilliseconds)));
        }
    }
}
