# Semantic Introspection: End-User Usage & Test Coverage

## Overview

Semantic introspection provides AI-driven schema discovery through two main GraphQL fields:
- **`__search`**: Query-based search across schema members with relevance scoring
- **`__definitions`**: Direct coordinate-based lookup of schema members

## Feature Enablement

### Configuration Method
- **Option Flag**: `EnableSemanticIntrospection` (boolean, default varies by context)
- **Core Entry Point**: `IReadOnlySchemaOptions.EnableSemanticIntrospection`
- **Fusion Gateway**: `FusionOptions.EnableSemanticIntrospection`
- **Schema Builder**: `.ModifyOptions(o => o.EnableSemanticIntrospection = true/false)`
  - Fusion: src/HotChocolate/Fusion/src/Fusion.Execution/Execution/FusionOptions.cs:line_number
  - Core: src/HotChocolate/Core/src/Types/IReadOnlySchemaOptions.cs:174-180

**Constraint**: When core introspection is disabled, semantic introspection is also disabled regardless of this setting (src/HotChocolate/Core/src/Types/IReadOnlySchemaOptions.cs:177-178).

## `__search` Field

### Query Structure
**Signature:**
```
__search(
  query: String!           # Search text (field names, descriptions, natural language)
  first: Int               # Limit results (default: no limit)
  after: String            # Cursor for pagination
  min_score: Float         # Filter results by minimum relevance score
): [SearchResult!]!
```

### Response Shape
```graphql
type SearchResult {
  coordinate: String!      # Fully qualified schema member (e.g., "User", "Query.userByEmail", "Product.name")
  score: Float!            # Relevance score (0.0-1.0, exact matches = 1.0)
  cursor: String           # Base64-encoded cursor for pagination
  pathsToRoot: [[String]]! # Paths from root query to this member
  definition: SearchableDefinition  # Union of __Type, __Field, __EnumValue
}

union SearchableDefinition = __Type | __Field | __EnumValue
```

### Usage Examples

#### Example 1: Basic Search by Field Name
**Query** (Fusion.AspNetCore.Tests:line 21-30):
```graphql
{
    __search(query: "user") {
        coordinate
        score
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 36-63):
```json
{
  "data": {
    "__search": [
      {
        "coordinate": "User",
        "score": 1
      },
      {
        "coordinate": "Query.userByEmail",
        "score": 0.8974776268005371
      },
      {
        "coordinate": "User.name",
        "score": 0.71161288022995
      },
      {
        "coordinate": "User.email",
        "score": 0.71161288022995
      },
      {
        "coordinate": "User.age",
        "score": 0.6750305891036987
      }
    ]
  }
}
```

#### Example 2: Search by Description
**Query** (Fusion.AspNetCore.Tests:line 77-86):
```graphql
{
    __search(query: "email address") {
        coordinate
        score
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 90-107):
```json
{
  "data": {
    "__search": [
      {
        "coordinate": "User.email",
        "score": 1
      },
      {
        "coordinate": "Query.userByEmail",
        "score": 0.9191438555717468
      }
    ]
  }
}
```

#### Example 3: Pagination with Cursors
**First Page** (Execution.Tests:line 272-280):
```graphql
{
    __search(query: "product", first: 1) {
        cursor
        coordinate
    }
}
```

**Response** (Execution.Tests:line 303-315):
```json
{
  "data": {
    "__search": [
      {
        "cursor": "AQAAAA==",
        "coordinate": "Product"
      }
    ]
  }
}
```

**Second Page** (Execution.Tests:line 288-300):
```graphql
query($after: String) {
    __search(query: "product", first: 1, after: $after) {
        cursor
        coordinate
    }
}
```
Variables: `{ "after": "AQAAAA==" }`

**Response** (Execution.Tests:line 317-329):
```json
{
  "data": {
    "__search": [
      {
        "cursor": "AgAAAA==",
        "coordinate": "Product.name"
      }
    ]
  }
}
```

#### Example 4: Score Filtering
**Query** (Fusion.AspNetCore.Tests:line 284-293):
```graphql
{
    __search(query: "product", first: 100, min_score: 0.9) {
        coordinate
        score
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 297-310):
```json
{
  "data": {
    "__search": [
      {
        "coordinate": "Product",
        "score": 1
      }
    ]
  }
}
```

#### Example 5: Natural Language Queries (Core Only)
**Query** (Execution.Tests:line 880-897):
```graphql
{
    __search(query: "How do I look up a user by their email address?") {
        coordinate
        score
        definition {
            ... on __Field {
                fieldName: name
                description
            }
            ... on __Type {
                typeName: name
                kind
            }
        }
    }
}
```

**Response** (Execution.Tests:line 901-973):
```json
{
  "data": {
    "__search": [
      {
        "coordinate": "Query.userByEmail",
        "score": 1,
        "definition": {
          "fieldName": "userByEmail",
          "description": "Retrieve a user by their email address"
        }
      },
      {
        "coordinate": "User.email",
        "score": 0.5982846021652222,
        "definition": {
          "fieldName": "email",
          "description": "The email address of the user"
        }
      },
      {
        "coordinate": "User",
        "score": 0.1880880743265152,
        "definition": {
          "typeName": "User",
          "kind": "OBJECT"
        }
      }
    ]
  }
}
```

#### Example 6: Resolving Definitions within Search Results
**Query** (Fusion.AspNetCore.Tests:line 571-588):
```graphql
{
    __search(query: "userByEmail") {
        coordinate
        definition {
            ... on __Field {
                name
                description
                args {
                    name
                }
            }
        }
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 593-669):
```json
{
  "data": {
    "__search": [
      {
        "coordinate": "Query.userByEmail",
        "definition": {
          "name": "userByEmail",
          "description": "Retrieve a user by their email address",
          "args": [
            {
              "name": "email"
            }
          ]
        }
      },
      {
        "coordinate": "User.email",
        "definition": {
          "name": "email",
          "description": "The email address of the user",
          "args": []
        }
      },
      {
        "coordinate": "User",
        "definition": {}
      },
      {
        "coordinate": "Query.orderById",
        "definition": {
          "name": "orderById",
          "description": "Retrieve an order by its unique identifier",
          "args": [
            {
              "name": "id"
            }
          ]
        }
      },
      {
        "coordinate": "Query.productSearch",
        "definition": {
          "name": "productSearch",
          "description": "Search for products by name or category",
          "args": [
            {
              "name": "term"
            }
          ]
        }
      },
      {
        "coordinate": "User.name",
        "definition": {
          "name": "name",
          "description": "The full name of the user",
          "args": []
        }
      },
      {
        "coordinate": "User.age",
        "definition": {
          "name": "age",
          "description": "The age of the user in years",
          "args": []
        }
      },
      {
        "coordinate": "Float",
        "definition": {}
      }
    ]
  }
}
```

#### Example 7: Paths to Root
**Query** (Fusion.AspNetCore.Tests:line 429-439):
```graphql
{
    __search(query: "product name") {
        coordinate
        pathsToRoot
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 443-504):
```json
{
  "data": {
    "__search": [
      {
        "coordinate": "Product.name",
        "pathsToRoot": [
          [
            "Query.productSearch",
            "Product.name"
          ]
        ]
      },
      {
        "coordinate": "Query.productSearch",
        "pathsToRoot": [
          [
            "Query.productSearch"
          ]
        ]
      },
      {
        "coordinate": "User.name",
        "pathsToRoot": [
          [
            "Query.userByEmail",
            "User.name"
          ]
        ]
      },
      {
        "coordinate": "Product",
        "pathsToRoot": [
          [
            "Query.productSearch"
          ]
        ]
      },
      {
        "coordinate": "Product.category",
        "pathsToRoot": [
          [
            "Query.productSearch",
            "Product.category"
          ]
        ]
      },
      {
        "coordinate": "Product.price",
        "pathsToRoot": [
          [
            "Query.productSearch",
            "Product.price"
          ]
        ]
      }
    ]
  }
}
```

#### Example 8: Empty Search Results
**Query** (Fusion.AspNetCore.Tests:line 395-405):
```graphql
{
    __search(query: "xyznonexistent") {
        coordinate
        score
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 409-416):
```json
{
  "data": {
    "__search": []
  }
}
```

### Error Cases

#### Error 1: `first` Exceeds Limit (max 150)
**Query** (Fusion.AspNetCore.Tests:line 120-129):
```graphql
{
    __search(query: "product", first: 151) {
        coordinate
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 175-189):
```json
{
  "data": null,
  "errors": [
    {
      "message": "The `first` argument must not exceed 150.",
      "path": [
        "__search"
      ]
    }
  ]
}
```

#### Error 2: `first` Less Than or Equal to Zero
**Query** (Fusion.AspNetCore.Tests:line 201-210):
```graphql
{
    __search(query: "product", first: 0) {
        coordinate
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 214-228):
```json
{
  "data": null,
  "errors": [
    {
      "message": "The `first` argument must be greater than zero.",
      "path": [
        "__search"
      ]
    }
  ]
}
```

#### Error 3: Field Doesn't Exist When Disabled
**Query** (Fusion.AspNetCore.Tests:line 1019-1027):
```graphql
{
    __search(query: "user") {
        coordinate
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 1032-1054):
```json
{
  "errors": [
    {
      "message": "The field `__search` does not exist on the type `Query`.",
      "locations": [
        {
          "line": 2,
          "column": 5
        }
      ],
      "extensions": {
        "type": "Query",
        "field": "__search",
        "responseName": "__search",
        "specifiedBy": "https://spec.graphql.org/September2025/#sec-Field-Selections"
      }
    }
  ]
}
```

## `__definitions` Field

### Query Structure
**Signature:**
```
__definitions(coordinates: [String!]!): [Definition!]!
```

### Response Shape
```graphql
union Definition = __Type | __Field | __EnumValue
```

### Usage Examples

#### Example 1: Lookup Type by Coordinate
**Query** (Fusion.AspNetCore.Tests:line 773-784):
```graphql
{
    __definitions(coordinates: ["User"]) {
        ... on __Type {
            name
            kind
            fields {
                name
            }
        }
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 788-812):
```json
{
  "data": {
    "__definitions": [
      {
        "name": "User",
        "kind": "OBJECT",
        "fields": [
          {
            "name": "age"
          },
          {
            "name": "email"
          },
          {
            "name": "name"
          }
        ]
      }
    ]
  }
}
```

#### Example 2: Lookup Field by Coordinate
**Query** (Fusion.AspNetCore.Tests:line 825-843):
```graphql
{
    __definitions(coordinates: ["Query.userByEmail"]) {
        ... on __Field {
            name
            description
            args {
                name
                type {
                    name
                    kind
                }
            }
        }
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 847-869):
```json
{
  "data": {
    "__definitions": [
      {
        "name": "userByEmail",
        "description": "Retrieve a user by their email address",
        "args": [
          {
            "name": "email",
            "type": {
              "name": null,
              "kind": "NON_NULL"
            }
          }
        ]
      }
    ]
  }
}
```

#### Example 3: Lookup Multiple Coordinates
**Query** (Fusion.AspNetCore.Tests:line 883-896):
```graphql
{
    __definitions(coordinates: ["User", "Product", "Query.orderById"]) {
        ... on __Type {
            typeName: name
            kind
        }
        ... on __Field {
            fieldName: name
            description
        }
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 901-922):
```json
{
  "data": {
    "__definitions": [
      {
        "typeName": "User",
        "kind": "OBJECT"
      },
      {
        "typeName": "Product",
        "kind": "OBJECT"
      },
      {
        "fieldName": "orderById",
        "description": "Retrieve an order by its unique identifier"
      }
    ]
  }
}
```

#### Example 4: Lookup Enum Value by Coordinate
**Query** (Fusion.AspNetCore.Tests:line 979-990):
```graphql
{
    __definitions(coordinates: ["OrderStatus.PENDING"]) {
        ... on __EnumValue {
            name
            description
        }
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 994-1007):
```json
{
  "data": {
    "__definitions": [
      {
        "name": "PENDING",
        "description": "Order is pending processing"
      }
    ]
  }
}
```

### Error Cases

#### Error 1: Coordinates Exceed Limit (max 150)
**Query** (Fusion.AspNetCore.Tests:line 244-252):
```graphql
{
    __definitions(coordinates: ["User", "User", "User", ...]) {
        ... on __Type {
            name
        }
    }
}
```
(151 coordinates total)

**Response** (Fusion.AspNetCore.Tests:line 257-271):
```json
{
  "data": null,
  "errors": [
    {
      "message": "The `coordinates` argument must not exceed 150 items.",
      "path": [
        "__definitions"
      ]
    }
  ]
}
```

#### Error 2: Unknown Coordinate
**Query** (Fusion.AspNetCore.Tests:line 938-948):
```graphql
{
    __definitions(coordinates: ["User", "NonExistentType", "Query.orderById"]) {
        ... on __Type {
            typeName: name
        }
        ... on __Field {
            fieldName: name
        }
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 952-966):
```json
{
  "data": null,
  "errors": [
    {
      "message": "No schema member was found for the coordinate 'NonExistentType'.",
      "path": [
        "__definitions"
      ]
    }
  ]
}
```

Also in Execution.Tests, snapshot file:
(Execution.Tests:__snapshots__/SemanticIntrospectionTests.Definitions_Should_ErrorOn_UnknownCoordinate.snap)

#### Error 3: Field Doesn't Exist When Disabled
**Query** (Fusion.AspNetCore.Tests:line 1069-1077):
```graphql
{
    __definitions(coordinates: ["User"]) {
        ... on __Type {
            name
        }
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 1081-1103):
```json
{
  "errors": [
    {
      "message": "The field `__definitions` does not exist on the type `Query`.",
      "locations": [
        {
          "line": 2,
          "column": 5
        }
      ],
      "extensions": {
        "type": "Query",
        "field": "__definitions",
        "responseName": "__definitions",
        "specifiedBy": "https://spec.graphql.org/September2025/#sec-Field-Selections"
      }
    }
  ]
}
```

## Test Coverage Differences: Core vs Fusion

### Core Tests (Execution.Tests)
**File**: src/HotChocolate/Core/test/Execution.Tests/SemanticIntrospectionTests.cs

**Additional Natural Language Tests** (Execution.Tests only):
- "How do I look up a user by their email address?" (line 880-973)
- "I want to search for products to buy" (line 983-1037)
- "How can I track the status of my order?" (line 1046-1156)

**Additional PathsToRoot Tests** (Execution.Tests only):
- Root type fields (line 1243-1277)
- Nested type fields (line 1280-1315)
- Object types (line 1318-1352)
- Scalar types (line 1355-1390)
- Enum types (line 1393-1437)
- Enum values (line 1440-1476)
- Root types (line 1479-1509)

**Schema Building**: Uses `SchemaBuilder` with `AddQueryType<T>`, inline type definitions

### Fusion Tests (Fusion.AspNetCore.Tests)
**File**: src/HotChocolate/Fusion/test/Fusion.AspNetCore.Tests/SemanticIntrospectionTests.cs

**Coverage**: Same core functionality tests as Core, but executed through HTTP client against ASP.NET Core gateway

**Schema Format**: Uses SDL (GraphQL schema language) string
(Fusion.AspNetCore.Tests:line 1123-1177)

**Configuration**: Uses gateway builder with `CreateGatewayAsync()` and option flag
(Fusion.AspNetCore.Tests:line 1105-1121)

## Coordinate Format & Ranking

### Ranking in Descending Score Order
**Query** (Fusion.AspNetCore.Tests:line 516-526):
```graphql
{
    __search(query: "product", first: 100) {
        coordinate
        score
    }
}
```

**Response** (Fusion.AspNetCore.Tests:line 530-559):
```json
{
  "data": {
    "__search": [
      {
        "coordinate": "Product",
        "score": 1
      },
      {
        "coordinate": "Product.category",
        "score": 0.8174113631248474
      },
      {
        "coordinate": "Product.name",
        "score": 0.8174113631248474
      },
      {
        "coordinate": "Product.price",
        "score": 0.7237380146980286
      },
      {
        "coordinate": "Query.productSearch",
        "score": 0.6175786256790161
      }
    ]
  }
}
```

### Coordinate Patterns
- **Type**: `TypeName` (e.g., `"User"`, `"Product"`)
- **Field**: `Type.fieldName` (e.g., `"Query.userByEmail"`, `"User.email"`)
- **Enum Value**: `EnumName.VALUE` (e.g., `"OrderStatus.PENDING"`)
- **Scalar Type**: `ScalarName` (e.g., `"String"`, `"Float"`, `"Decimal"`)

## Edge Cases Covered

### 1. No Matches
Empty list returned (Fusion.AspNetCore.Tests:line 386-417)

### 2. Field Definition Resolution
- **As Field**: Returns name, description, args (Fusion.AspNetCore.Tests:line 562-670)
- **As Type**: Returns name, kind, fields (Fusion.AspNetCore.Tests:line 673-757)

### 3. Pagination Boundaries
- Cursor encoding: Base64 (e.g., `"AQAAAA=="`, `"AgAAAA=="`)
- First page and subsequent pages (Fusion.AspNetCore.Tests:line 313-383, Execution.Tests:line 266-330)

### 4. Score Filtering
Only results matching `min_score` threshold (Fusion.AspNetCore.Tests:line 274-310)

### 5. Disabled State
- Both `__search` and `__definitions` return field-not-found error
- Error extensions include type, field name, and GraphQL spec reference
- (Fusion.AspNetCore.Tests:line 1010-1103, Execution.Tests:line 1159-1240)

### 6. Argument Validation
- `first` must be > 0 and ≤ 150
- `coordinates` must contain ≤ 150 items
- Violations return validation errors with clear messages

## Schema Test Environment

### Query Type Definition
```graphql
type Query {
  "Retrieve a user by their email address"
  userByEmail(email: String!): User
  "List all users with optional filtering"
  users: [User]
  "Search for products by name or category"
  productSearch(term: String!): [Product]
  "Retrieve an order by its unique identifier"
  orderById(id: ID!): Order
}
```

### Object Types
```graphql
"A registered user of the system"
type User {
  "The full name of the user"
  name: String!
  "The email address of the user"
  email: String!
  "The age of the user in years"
  age: Int!
}

"A product available for purchase"
type Product {
  "The product name"
  name: String!
  "The product price in dollars"
  price: Decimal!
  "The product category"
  category: String!
}

"A customer order"
type Order {
  "The unique order identifier"
  id: ID!
  "The order total amount"
  total: Decimal!
  "The current order status"
  status: OrderStatus
}
```

### Enum Type
```graphql
"The status of an order"
enum OrderStatus {
  "Order is pending processing"
  PENDING
  "Order has been shipped"
  SHIPPED
  "Order has been delivered"
  DELIVERED
  "Order has been cancelled"
  CANCELLED
}
```

## Summary Table

| Feature | `__search` | `__definitions` |
|---------|-----------|-----------------|
| **Purpose** | Find schema members by query | Direct coordinate lookup |
| **Arguments** | `query` (required), `first`, `after`, `min_score` | `coordinates` (required, array) |
| **Returns** | Array of SearchResult (with score, cursor, pathsToRoot) | Array of __Type \| __Field \| __EnumValue |
| **Limit** | `first` max 150, implicit result limit | `coordinates` max 150 items |
| **Matching** | Field names, descriptions, natural language | Exact coordinate match |
| **Pagination** | Cursor-based | N/A (all requested returned or error) |
| **Disabled Behavior** | Field not found error | Field not found error |
| **Core Support** | Yes, including natural language | Yes |
| **Fusion Support** | Yes (HTTP + ASP.NET) | Yes (HTTP + ASP.NET) |
