# Nightmap

**Algorithmic 17-Factor Astronomy Night Planner**

Nightmap is an astronomy tool that helps an amateur astronomer plan out an optimized skywatching session.

Stargazing is rather unpredictable. You drive 30 minutes to a rural dark site to look at the sky with a telescope, and clouds start rolling in. Or it starts to rain, or nothing interesting is in the sky. Congrats, you just wasted your night. Your telescope can't see through clouds.

Predicting the many factors that can ruin astronomy is time consuming. Everything Nightmap does comes down to checking all those factors for you and answering two questions at the click of a button:

1. **Should I go look at stars tonight?**
2. **If so, what should I look at, and when?**

## Should I go?

Nightmap looks for obstacles in the sky: cloud cover, seeing, transparency, stability, wind, dew point, precipitation, visibility, moonlight, and darkness. Each half hour gets a score, and one bad factor, like solid cloud, sinks the whole night. The verdict is GO, CAUTION, or NO-GO. It also scans the next 72 hours for a better night.

## What should I look at?

You have a limited time to go stargazing, and each planet, galaxy, or star cluster is only available for part of the night. Moving between them costs time, too. You can't visit them all, so Nightmap finds the best targets for your time, using an algorithm called the Greedy Randomized Adaptive Search Procedure (GRASP).

You put in your own telescope profile, so it knows what your scope can actually see. The map shows where to look, plus a bright star to start from, so you don't need your phone.

The result is a list of targets in the perfect spots, at the perfect times, wasting no time whatsoever.

## The toolbox

- **C# / .NET** runs the whole program
- **MonoGame** draws the menus and live sky map
- **NASA CSPICE** computes where the planets, Moon, and Sun are, through a P/Invoke wrapper I wrote that lets C# call C functions
