using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AdoLite.Core.Interfaces;
using AdoLite.Core.Base;
using Microsoft.Extensions.Logging;

namespace AdoLite.Postgres
{
   
        public class PostgresDataContext : DataQuery, IDataContext
        {
            public IDataJSONServices JsonServices { get; }

            public PostgresDataContext(
                string connectionString,
                IDataJSONServices jsonServices,
                ILogger<DataQuery>? logger = null,
                ResiliencyOptions? resiliencyOptions = null
                ) : base(connectionString, logger, resiliencyOptions)
            {
                JsonServices = jsonServices ?? throw new ArgumentNullException(nameof(jsonServices));
            }

 
        }

    }
