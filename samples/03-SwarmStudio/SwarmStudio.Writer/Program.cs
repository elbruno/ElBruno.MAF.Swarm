using FoundrySwarm;
using SwarmStudio.WorkerDefaults;

SwarmWorker.Run(args, "writer", ArticleAgentInstructions.Writer(article: false));
