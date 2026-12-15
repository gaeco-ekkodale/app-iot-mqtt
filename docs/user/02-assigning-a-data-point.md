# Assigning a data point

A gateway can name the node a metric is about (`gaecoNodeId`); then the app links it by itself. All
other data points wait under **Zuordnung**:

- If more than one use case is assigned to the app and the data point fits several, choose the use
  case it is written to.
- You need write rights on IoT data points in that use case; otherwise the app refuses the assignment.
- A data point is written into the building graph only once it has a use case and that use case may
  write IoT data points. Until then the app lists it with its Sparkplug address only. Properties the
  use case may not write are sent later, once it may.
