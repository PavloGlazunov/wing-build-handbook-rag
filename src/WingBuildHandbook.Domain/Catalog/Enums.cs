namespace WingBuildHandbook.Domain.Catalog;

public enum ComponentType { FlightController, Gps, Receiver, Esc, Vtx, Camera, Servo, Motor, Battery, Airframe, Other }

/// <summary>Where a part takes its power from; drives the power-rail compatibility rules.</summary>
public enum PowerInput { BatteryDirect, Bec5V, Bec6V, Bec9V, Bec12V, None }

public enum VideoSystem { Analog, DigitalHd, None }

public enum FrequencyBand { Band900MHz, Band2_4GHz, Band5_8GHz, Band1_3GHz }

public enum Chemistry { LiPo, LiIon }

public enum MissionPreset { LongRange, Trainer, Sport, Glider, Racer }

public sealed record BecOutput(double Voltage, double MaxCurrentA);
