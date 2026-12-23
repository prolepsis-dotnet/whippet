# Whippet and the Prolepsis BSON library

> **Unofficial.** These packages are community builds from Prolepsis. They are not affiliated with, endorsed by, or supported by MongoDB.

Whippet is a .NET driver for MongoDB, forked from version 3.14.1 of the [MongoDB .NET/C# driver](https://github.com/mongodb/mongo-csharp-driver).

| Package | Contents |
|---|---|
| `Prolepsis.Bson` | The BSON library. The assembly and namespaces are still `MongoDB.Bson`, so use it instead of MongoDB's `MongoDB.Bson` package, not together with it. |
| `Prolepsis.Whippet` | The driver. The namespace is `MongoDB.Whippet` instead of `MongoDB.Driver`. |
| `Prolepsis.Whippet.Encryption` | Client-side encryption. |
| `Prolepsis.Whippet.Auth.Aws` | AWS authentication. |

## Usage

```csharp
using MongoDB.Bson;
using MongoDB.Whippet;

var client = new MongoClient("mongodb://localhost:27017");
var collection = client.GetDatabase("foo").GetCollection<BsonDocument>("bar");

await collection.InsertOneAsync(new BsonDocument("Name", "Jack"));
var list = await collection.Find(new BsonDocument("Name", "Jack")).ToListAsync();
```

## Feedback

Please [open an issue](https://github.com/prolepsis-dotnet/whippet/issues) in the Prolepsis repository. Please don't report problems with these packages to MongoDB.

## Licence

Apache-2.0, as for the original driver. Copyright 2010-present MongoDB Inc.
