using System.Collections.Generic;

namespace Nightmap
{
    //data structures for sky objects


    public class SkyObject
    {
        public string Name;
        public double RA;
        public double Dec;
    }

    public class Star : SkyObject
    {
        public double Magnitude;
        public string SpectralType;
        public int HipId;
    }

    public class DeepSkyObject : SkyObject
    {
        public string Type;
        public double Magnitude;
    }

    public class ConstellationLine
    {
        public string Abbreviation;
        public List<int> HipSequence;
    }

    public class Planet : SkyObject
    {
        public double DistanceAU;
        public (byte R, byte G, byte B) Color;

        public Planet(string name, double ra, double dec, double distanceAu)
        {
            Name = name;
            RA = ra;
            Dec = dec;
            DistanceAU = distanceAu;
            Color = GetColorForPlanet(name);
        }

        private static (byte R, byte G, byte B) GetColorForPlanet(string name) => name switch
        {
            "Mercury" => (169, 169, 169),
            "Venus" => (218, 165, 32),
            "Mars" => (188, 39, 50),
            "Jupiter" => (205, 133, 63),
            "Saturn" => (210, 180, 140),
            "Uranus" => (175, 238, 238),
            "Neptune" => (72, 61, 139),
            _ => (255, 255, 255)
        };
    }

    public class Moon : SkyObject
    {
        public double Phase;
    }

    public class Sun : SkyObject
    {
    }

    public enum CatalogFamily
    {
        Messier,
        Caldwell
    }

    //Extended = smudge, PointLike = dot
    public enum TargetOpticalClass
    {
        PointLike,
        Extended
    }

    //what the thing actually is
    public enum ObjectKind
    {
        Other,
        Galaxy,
        GlobularCluster,
        OpenCluster,
        PlanetaryNebula,
        EmissionNebula,      // diffuse / bright nebulae
        ReflectionNebula,
        SupernovaRemnant,
        DoubleStar
    }

    //unified both messier and caldwell into one data structure
    public class CatalogTarget : DeepSkyObject
    {
        public string CatalogId;           // "M42" / "C14"
        public CatalogFamily Family;
        public int? NgcId;
        public string CommonName;          // null if the catalog gave no popular name

        public double? SizeArcmin;         // major axis
        public double? SizeMinorArcmin;    // minor axis (null = same as major)

        //average brightness per bit of sky (mag/arcsec^2)
        public double? SurfaceBrightness;

        public ObjectKind Kind = ObjectKind.Other;

        //fudge factor: negative = easier to see, positive = harder
        public double SbAdjust;

        public string Constellation;       // caldwell only
        public TargetOpticalClass OpticalClass;

        public bool HasCommonName => !string.IsNullOrWhiteSpace(CommonName);
    }
}
