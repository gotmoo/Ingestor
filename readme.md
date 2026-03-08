\## Data Ingestor



This project enables data ingestion from various sources via a plugin per source. 



The main application handles data processing and storage in an initial database table, with methods to transform and copy this data to a managed staging table and a log of activities. It also manages secret retrieval from configured sources as specified by the plugins.



Plugins are loosely coupled to the host application and discovered at launch.



All this while leveraging the speed of .NET 10 C# optimizations.





