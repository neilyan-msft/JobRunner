using JobRunner.Configuration;
using JobRunner.Services;
using JobRunner.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<JobRunnerOptions>(
    builder.Configuration.GetSection(JobRunnerOptions.SectionName));

builder.Services.AddSingleton<JobExecutor>();
builder.Services.AddSingleton<JobScheduler>();

builder.Services.AddHostedService<FileWatcherService>();
builder.Services.AddHostedService<SchedulerService>();
builder.Services.AddHostedService<ConsoleInputService>();

var host = builder.Build();

Console.WriteLine("Job Runner started. Watching for .sh files in JobPool/");
Console.WriteLine("Commands: Status, Kill <id>. Press Ctrl+C to quit.");

await host.RunAsync();
