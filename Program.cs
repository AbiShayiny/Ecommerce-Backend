            string prompt, int maxLength, bool mask, CancellationToken cancellationToken)
        {
            var buffer = new char[maxLength];
            var length = 0;
            var exceededLimit = false;
            Console.Write(prompt);

            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!Console.KeyAvailable)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
                        continue;
                    }

                    var key = Console.ReadKey(intercept: true);

                    if (key.Key == ConsoleKey.Enter)
                    {
                        return exceededLimit ? null : new string(buffer, 0, length);
                    }

                    if (exceededLimit)
                    {
                        continue;
                    }

                    if (key.Key == ConsoleKey.Backspace)
                    {
                        if (length > 0)
                        {
                            buffer[--length] = '\0';
                            Console.Write("\b \b");
                        }

                        continue;
                    }

                    if (char.IsControl(key.KeyChar))
                    {
                        continue;
                    }

                    if (length == buffer.Length)
                    {
                        exceededLimit = true;
                        continue;
                    }

                    buffer[length++] = key.KeyChar;
                    Console.Write(mask ? '*' : key.KeyChar);
                }
            }
            finally
            {
                Array.Clear(buffer, 0, buffer.Length);
                Console.WriteLine();
            }
        }

        private static async Task<int> SeedRolesAsync(string[] args)
        {
            using var cancellation = new CancellationTokenSource();

            ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };

            Console.CancelKeyPress += cancelHandler;

            try
            {
                cancellation.Token.ThrowIfCancellationRequested();

                await using (var app = BuildApplication(args, seedRoles: true))
                {
                    cancellation.Token.ThrowIfCancellationRequested();

                    await using var scope = app.Services.CreateAsyncScope();
                    var seeder = scope.ServiceProvider.GetRequiredService<IdentityRoleSeeder>();

                    await seeder.SeedAsync(cancellation.Token);
                }

                cancellation.Token.ThrowIfCancellationRequested();
                Console.WriteLine("Identity role provisioning completed successfully.");
                return 0;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                Console.Error.WriteLine(
                    "Identity role provisioning was canceled. Previously committed roles may remain.");
                return 130;
            }
            catch (Exception)
            {
                Console.Error.WriteLine(
                    "Identity role provisioning failed. Verify the target environment, "
                    + "Identity schema, and existing role names.");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }
    }
}
