namespace AORebirth.Database.Domain.Accounts
{
    using System;
    using System.Data;
    using MySqlConnector;

    public sealed partial class MySqlAccountDao
    {
        public MySqlAccountDao()
            : this(OpenConfiguredMySqlConnection)
        {
        }

        private static IDbConnection OpenConfiguredMySqlConnection()
        {
            IDbConnection connection = Connector.GetConnection();
            if (connection is MySqlConnection)
            {
                return connection;
            }

            if (connection != null)
            {
                connection.Dispose();
            }

            throw new NotSupportedException("Account persistence requires the configured MySQL provider.");
        }
    }
}
